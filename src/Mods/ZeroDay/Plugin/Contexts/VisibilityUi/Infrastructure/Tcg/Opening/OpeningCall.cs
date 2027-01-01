using System;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ZeroDay.Contexts.VisibilityUi.Application;
using Hshop;
using Hshop.Game;
using Hshop.Tcg;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal sealed class OpeningCall(
    TcgGame owner,
    TcgCollection collection,
    TcgSet set,
    string source,
    PlayerHands? hands,
    Product? pack
)
{
    private readonly OpeningGameCalls _engine = OpeningGameCalls.Current;
    private readonly ShopGame _game = owner.game;
    private readonly GameState _state = owner.game.state;
    private readonly HeldPackDebit? _stock = hands is null ? null : new(hands, pack!);
    private CursorLockMode _priorCursor;
    private bool _priorCursorVisible;
    private bool _modalOwned;
    private bool _cursorOwned;
    private bool _entered;
    private bool _crediting;
    private bool _waitStarted;
    private TcgPackOpening? _building;
    private bool _buildCompleted;
    private TcgPackOpening? _opening;

    internal bool Committed { get; private set; }

    internal bool Matches(TcgGame tcg, string setId, string route) =>
        ReferenceEquals(tcg, owner)
        && string.Equals(set.id, setId, StringComparison.Ordinal)
        && string.Equals(source, route, StringComparison.Ordinal);

    internal bool Enter()
    {
        if (_entered || !VisibilityUiModule.CanPatch || !IdentityMatches())
        {
            return false;
        }

        _entered = true;
        return true;
    }

    private bool IdentityMatches() =>
        SameOwner() && (_stock is null || _stock.IsHeldBy(_game.hands));

    private bool SameOwner() =>
        owner != null
        && _game != null
        && ReferenceEquals(owner.game, _game)
        && ReferenceEquals(owner.collection, collection)
        && ReferenceEquals(_game.state, _state)
        && ReferenceEquals(TcgSet.Load(set.id), set);

    private bool SameOpening() =>
        _opening != null
        && ReferenceEquals(_opening, _engine.Active)
        && ReferenceEquals(_opening.set, set)
        && ReferenceEquals(_opening.cam, _game.cam);

    internal void SetModal(ShopGame game, bool value)
    {
        if (!ReferenceEquals(game, _game))
        {
            throw new OpeningRejected(this);
        }

        if (!value)
        {
            return;
        }

        _priorCursor = _engine.CursorMode;
        _priorCursorVisible = _engine.CursorVisible;
        _modalOwned = !game.Modal;
        _engine.SetModal(game, true);
    }

    internal void SetCursor(CursorLockMode mode)
    {
        _engine.CursorMode = mode;
        _cursorOwned = true;
    }

    internal void TrackBuild(TcgPackOpening opening)
    {
        if (ReferenceEquals(opening.set, set) && ReferenceEquals(opening.cam, _game.cam))
        {
            _building ??= opening;
        }
    }

    internal void CompleteBuild(TcgPackOpening opening)
    {
        _buildCompleted |= ReferenceEquals(opening, _building);
    }

    internal bool TrackOpening(TcgPackOpening? opening)
    {
        if (opening != null && ReferenceEquals(opening, _engine.Active))
        {
            if (ReferenceEquals(opening, _building))
            {
                _opening = opening;
            }

            return _buildCompleted && _opening != null;
        }

        return false;
    }

    internal void TrackWait() => _waitStarted = _opening != null;

    internal void RestoreUi()
    {
        if (_waitStarted || (_engine.Active != null && !ReferenceEquals(_opening, _engine.Active)))
        {
            return;
        }

        bool restoreCursor = _cursorOwned && _engine.CursorMode == CursorLockMode.Confined;
        bool restoreVisibility = _modalOwned && _engine.CursorVisible;
        try
        {
            TcgPackOpening? release = _opening ?? _building;
            if (release != null)
            {
                _engine.Finish(release);
            }
        }
        finally
        {
            if (_game != null && ReferenceEquals(owner.game, _game) && _modalOwned && _game.Modal)
            {
                _engine.SetModal(_game, false);
            }

            if (restoreCursor)
            {
                _engine.CursorMode = _priorCursor;
            }

            if (restoreVisibility)
            {
                _engine.CursorVisible = _priorCursorVisible;
            }
        }
    }

    internal void Credit(TcgCollection current, IEnumerable<TcgPull> pulls)
    {
        if (_crediting || Committed)
        {
            throw new OpeningRejected(this);
        }

        _crediting = true;
        try
        {
            CreditOnce(current, pulls.ToArray());
        }
        finally
        {
            _crediting = false;
        }
    }

    private void CreditOnce(TcgCollection current, TcgPull[] cards)
    {
        if (
            !_entered
            || _opening == null
            || !ReferenceEquals(_opening, _engine.Active)
            || !ReferenceEquals(current, collection)
            || !IdentityMatches()
            || !VisibilityUiModule.CanPatch
            || cards.Length == 0
            || cards.Length != set.cardsPerPack
            || cards.Any(pull =>
                pull.card?.rarity is null
                || string.IsNullOrEmpty(pull.card.id)
                || !ReferenceEquals(set.Card(pull.card.id), pull.card)
            )
        )
        {
            throw new OpeningRejected(this);
        }

        if (!OpeningSettlement.TryCommit(new GameCredit(this, collection, set.id, cards)))
        {
            throw new OpeningRejected(this);
        }
    }

    private sealed class GameCredit(
        OpeningCall call,
        TcgCollection collection,
        string setId,
        TcgPull[] cards
    ) : IOpeningCredit
    {
        private readonly CreditJournal _journal = new(collection, cards);
        private readonly PromoDebit? _promo = call._stock is null
            ? new PromoDebit(collection, setId)
            : null;

        public bool Reserve() => _promo?.TryReserve() ?? true;

        public void AddPulls() => collection.AddPulls(cards);

        public bool VerifyCredit() =>
            _journal.HasExactCredit() && call.IdentityMatches() && (_promo?.HasDebit ?? true);

        public bool SettleDebitAndVerify()
        {
            if (call._stock is not { } stock)
            {
                return true;
            }

            _journal.RecordVerifiedCredit();
            if (stock.Place() == HeldPlacement.Retained)
            {
                return false;
            }

            bool verified = false;
            try
            {
                verified =
                    VisibilityUiModule.CanPatch
                    && call.SameOwner()
                    && call.SameOpening()
                    && stock.ProvesAdvance(call._game.hands, setId)
                    && _journal.HasExactCredit();
                return verified;
            }
            finally
            {
                if (!verified)
                {
                    stock.Quarantine();
                }
            }
        }

        public void MarkCommitted() => call.Committed = true;

        public void RollBackCredit() => _journal.RollBack();

        public void Refund() => _promo?.Refund();

        public void Finish() => call._stock?.Finish(call._game);
    }
}
