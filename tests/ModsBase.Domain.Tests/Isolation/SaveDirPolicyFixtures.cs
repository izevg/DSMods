using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.Domain.Isolation;
using Xunit;

namespace DojinshiShop.ModsBase.Domain.Tests.Isolation;

internal static class SaveDirPolicyFixtures
{
    internal const string PlayerSaveDir =
        @"C:\users\steamuser\AppData\LocalLow\Yonekodo Works\Doujin Shop Simulator";

    internal const string ProtonAliasSaveDir =
        @"Z:\home\player\.local\share\Steam\steamapps\compatdata\5538640\pfx\drive_c\users\steamuser\AppData\LocalLow\Yonekodo Works\Doujin Shop Simulator";

    internal const string ValidProtonSmokeDir = @"Z:\tmp\dojinshi-smoke-save.abc123";

    internal static FakePathIdentityResolver CreatePosixResolver(string posixPersistent)
    {
        var resolver = new FakePathIdentityResolver(StringComparer.Ordinal);
        resolver.AddTempRoot("/tmp");
        resolver.AddNode("/", new PathIdentity(1, 0, 1, "/"));
        resolver.AddNode("/tmp", new PathIdentity(1, 0, 2, "/tmp"));
        resolver.AddNode("/home", new PathIdentity(1, 0, 4, "/home"));
        resolver.AddNode("/home/user", new PathIdentity(1, 0, 5, "/home/user"));
        resolver.AddNode("/home/user/.config", new PathIdentity(1, 0, 6, "/home/user/.config"));
        resolver.AddNode(
            "/home/user/.config/unity3d",
            new PathIdentity(1, 0, 7, "/home/user/.config/unity3d")
        );
        resolver.AddNode(
            "/home/user/.config/unity3d/Yonekodo Works",
            new PathIdentity(1, 0, 8, "/home/user/.config/unity3d/Yonekodo Works")
        );
        resolver.AddNode(posixPersistent, new PathIdentity(1, 0, 9, posixPersistent));
        return resolver;
    }

    internal static FakePathIdentityResolver CreateProtonResolver()
    {
        var resolver = new FakePathIdentityResolver(StringComparer.OrdinalIgnoreCase);
        resolver.AddTempRoot(@"Z:\tmp");

        const string pfx =
            "/home/player/.local/share/Steam/steamapps/compatdata/5538640/pfx/drive_c";
        const string saveUnix =
            pfx + "/users/steamuser/AppData/LocalLow/Yonekodo Works/Doujin Shop Simulator";

        resolver.AddNode(@"Z:\", new PathIdentity(20, 0, 1, "/"));
        resolver.AddNode(@"Z:\tmp", new PathIdentity(20, 0, 2, "/tmp"));
        resolver.AddNode(
            ValidProtonSmokeDir,
            new PathIdentity(20, 0, 3, "/tmp/dojinshi-smoke-save.abc123"),
            DisposableDirectoryState.FreshDisposable
        );

        resolver.AddNode(@"C:\", new PathIdentity(10, 0, 100, pfx));
        resolver.AddNode(@"C:\users", new PathIdentity(10, 0, 200, pfx + "/users"));
        resolver.AddNode(
            @"C:\users\steamuser",
            new PathIdentity(10, 0, 250, pfx + "/users/steamuser")
        );
        resolver.AddNode(
            @"C:\users\steamuser\AppData",
            new PathIdentity(10, 0, 300, pfx + "/users/steamuser/AppData")
        );
        resolver.AddNode(
            @"C:\users\steamuser\AppData\LocalLow",
            new PathIdentity(10, 0, 350, pfx + "/users/steamuser/AppData/LocalLow")
        );
        resolver.AddNode(
            @"C:\users\steamuser\AppData\LocalLow\Yonekodo Works",
            new PathIdentity(10, 0, 400, pfx + "/users/steamuser/AppData/LocalLow/Yonekodo Works")
        );
        resolver.AddNode(PlayerSaveDir, new PathIdentity(10, 0, 500, saveUnix));
        AddProtonAlias(resolver, pfx, saveUnix);
        return resolver;
    }

    internal static void AddProtonAlias(
        FakePathIdentityResolver resolver,
        string pfx,
        string saveUnix
    )
    {
        // Proton Z:\ alias of the same physical drive_c tree.
        resolver.AddNode(@"Z:\home", new PathIdentity(20, 0, 10, "/home"));
        resolver.AddNode(@"Z:\home\player", new PathIdentity(20, 0, 11, "/home/player"));
        resolver.AddNode(
            @"Z:\home\player\.local",
            new PathIdentity(20, 0, 12, "/home/player/.local")
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share",
            new PathIdentity(20, 0, 13, "/home/player/.local/share")
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam",
            new PathIdentity(20, 0, 14, "/home/player/.local/share/Steam")
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps",
            new PathIdentity(20, 0, 15, "/home/player/.local/share/Steam/steamapps")
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps\compatdata",
            new PathIdentity(20, 0, 16, "/home/player/.local/share/Steam/steamapps/compatdata")
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps\compatdata\5538640",
            new PathIdentity(
                20,
                0,
                17,
                "/home/player/.local/share/Steam/steamapps/compatdata/5538640"
            )
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps\compatdata\5538640\pfx",
            new PathIdentity(
                20,
                0,
                18,
                "/home/player/.local/share/Steam/steamapps/compatdata/5538640/pfx"
            )
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps\compatdata\5538640\pfx\drive_c",
            new PathIdentity(20, 0, 100, pfx)
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps\compatdata\5538640\pfx\drive_c\users",
            new PathIdentity(20, 0, 200, pfx + "/users")
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps\compatdata\5538640\pfx\drive_c\users\steamuser",
            new PathIdentity(20, 0, 250, pfx + "/users/steamuser")
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps\compatdata\5538640\pfx\drive_c\users\steamuser\AppData",
            new PathIdentity(20, 0, 300, pfx + "/users/steamuser/AppData")
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps\compatdata\5538640\pfx\drive_c\users\steamuser\AppData\LocalLow",
            new PathIdentity(20, 0, 350, pfx + "/users/steamuser/AppData/LocalLow")
        );
        resolver.AddNode(
            @"Z:\home\player\.local\share\Steam\steamapps\compatdata\5538640\pfx\drive_c\users\steamuser\AppData\LocalLow\Yonekodo Works",
            new PathIdentity(20, 0, 400, pfx + "/users/steamuser/AppData/LocalLow/Yonekodo Works")
        );
        resolver.AddNode(ProtonAliasSaveDir, new PathIdentity(20, 0, 500, saveUnix));
    }

    internal sealed class FakePathIdentityResolver(StringComparer comparer) : IPathIdentityResolver
    {
        private readonly Dictionary<string, PathIdentity> _identities = new(comparer);
        private readonly Dictionary<string, DisposableDirectoryState> _states = new(comparer);
        private readonly Dictionary<string, PathProbeKind> _pathProbeOverrides = new(comparer);
        private readonly Dictionary<string, LinkProbeKind> _linkProbeOverrides = new(comparer);
        private readonly HashSet<string> _symlinks = new(comparer);
        private readonly HashSet<string> _failedIdentities = new(comparer);
        private readonly List<string> _tempRoots = new();

        public void AddTempRoot(string root) => _tempRoots.Add(root);

        public void AddNode(
            string path,
            PathIdentity identity,
            DisposableDirectoryState state = DisposableDirectoryState.NotFresh,
            bool isSymlink = false
        )
        {
            _identities[path] = identity;
            _states[path] = state;
            if (isSymlink)
            {
                _symlinks.Add(path);
            }
        }

        public void SetDisposableState(string path, DisposableDirectoryState state) =>
            _states[path] = state;

        public void SetPathProbeOverride(string path, PathProbeKind kind) =>
            _pathProbeOverrides[path] = kind;

        public void SetLinkProbeOverride(string path, LinkProbeKind kind) =>
            _linkProbeOverrides[path] = kind;

        public void FailIdentityFor(string path) => _failedIdentities.Add(path);

        public PathProbeKind ProbePath(string path)
        {
            if (_pathProbeOverrides.TryGetValue(path, out PathProbeKind kind))
            {
                return kind;
            }

            return _identities.ContainsKey(path) ? PathProbeKind.Directory : PathProbeKind.NotFound;
        }

        public LinkProbeKind ProbeLink(string path)
        {
            if (_linkProbeOverrides.TryGetValue(path, out LinkProbeKind kind))
            {
                return kind;
            }

            if (_symlinks.Contains(path))
            {
                return LinkProbeKind.Link;
            }

            return _identities.ContainsKey(path) ? LinkProbeKind.NotLink : LinkProbeKind.NotFound;
        }

        public bool TryResolveIdentity(string path, out PathIdentity identity)
        {
            if (_failedIdentities.Contains(path))
            {
                identity = default;
                return false;
            }

            return _identities.TryGetValue(path, out identity);
        }

        public DisposableDirectoryState InspectDisposableDirectory(
            string path,
            string markerFileName
        ) =>
            _states.TryGetValue(path, out DisposableDirectoryState state)
                ? state
                : DisposableDirectoryState.NotFound;

        public IReadOnlyList<string> GetAllowedTempRoots() => _tempRoots;
    }
}
