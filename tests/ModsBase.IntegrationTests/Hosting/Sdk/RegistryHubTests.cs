using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Hosting.Sdk.Registries;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Hosting.Sdk;

public sealed class RegistryHubTests
{
    [Fact]
    public void DuplicateForeignAndLateWritesAreRejectedAndFrozenCatalogIsSortedAndImmutable()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.example.mod", scope, static () => true);
        var key = new RegistryKey<string>(new NamespacedId("org.example.mod", "items"));
        IContentRegistry<string> staged = tx.Define(key);

        Assert.Equal(
            PortStatus.Ready,
            staged.Register(new NamespacedId("org.example.mod", "zeta"), "Z")
        );
        Assert.Equal(
            PortStatus.Ready,
            staged.Register(new NamespacedId("org.example.mod", "alpha"), "A")
        );
        Assert.Equal(
            PortStatus.Denied,
            staged.Register(new NamespacedId("org.other.mod", "foreign"), "X")
        );
        Assert.Equal(PortStatus.Invalid, staged.Register(default, "Invalid"));

        tx.Freeze();
        Assert.True(staged.IsFrozen);
        Assert.Equal(
            PortStatus.WrongPhase,
            staged.Register(new NamespacedId("org.example.mod", "late"), "L")
        );

        tx.Publish();
        var readerTx = hub.CreateTransaction("org.reader.mod", scope, static () => true);
        IRegistry<NamespacedId, string> frozen = readerTx.Read(key);

        Assert.True(frozen.IsFrozen);
        Assert.Equal(2, frozen.Count);
        Assert.Equal(
            [
                new NamespacedId("org.example.mod", "alpha"),
                new NamespacedId("org.example.mod", "zeta"),
            ],
            frozen.Ids
        );
        Assert.True(frozen.TryGet(new NamespacedId("org.example.mod", "alpha"), out string value));
        Assert.Equal("A", value);
    }

    [Fact]
    public void DuplicateRegistrationMarksTransactionTaintedAndFailsFreeze()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.example.mod", scope, static () => true);
        var key = new RegistryKey<int>(new NamespacedId("org.example.mod", "dup"));
        IContentRegistry<int> staged = tx.Define(key);
        var id = new NamespacedId("org.example.mod", "same");

        Assert.Equal(PortStatus.Ready, staged.Register(id, 1));
        Assert.Equal(PortStatus.Conflict, staged.Register(id, 2));
        Assert.Throws<InvalidOperationException>(tx.Freeze);
    }

    [Fact]
    public void MutableEntriesCannotBeMutatedAfterFreezeAndHandlesBecomeStaleAfterTeardown()
    {
        var hub = new RegistryHub();
        bool publisherOpen = true;
        bool readerOpen = true;
        var publisherScope = new TeardownScope();
        var readerScope = new TeardownScope();

        var tx = hub.CreateTransaction("org.example.mod", publisherScope, () => publisherOpen);
        var listKey = new RegistryKey<IReadOnlyList<string>>(
            new NamespacedId("org.example.mod", "tags")
        );
        var arrayKey = new RegistryKey<string[]>(new NamespacedId("org.example.mod", "labels"));
        var entryId = new NamespacedId("org.example.mod", "primary");

        var mutableList = new List<string> { "alpha", "beta" };
        string[] mutableArray = ["one", "two"];
        IContentRegistry<IReadOnlyList<string>> listCatalog = tx.Define(listKey);
        IContentRegistry<string[]> arrayCatalog = tx.Define(arrayKey);
        Assert.Equal(PortStatus.Ready, listCatalog.Register(entryId, mutableList));
        Assert.Equal(PortStatus.Ready, arrayCatalog.Register(entryId, mutableArray));

        // Mutate caller inputs before and after Freeze.
        mutableList.Add("mutated-before");
        mutableArray[0] = "tampered-before";
        tx.Publish();
        mutableList.Add("mutated-after");
        mutableArray[1] = "tampered-after";

        var readerTx = hub.CreateTransaction("org.reader.mod", readerScope, () => readerOpen);
        IRegistry<NamespacedId, IReadOnlyList<string>> frozenList = readerTx.Read(listKey);
        IRegistry<NamespacedId, string[]> frozenArray = readerTx.Read(arrayKey);

        Assert.True(frozenList.TryGet(entryId, out IReadOnlyList<string> readList));
        Assert.Equal(["alpha", "beta"], readList);
        Assert.False(readList is List<string>);

        Assert.True(frozenArray.TryGet(entryId, out string[] readArray));
        Assert.Equal(["one", "two"], readArray);
        readArray[0] = "reader-tampered";
        Assert.True(frozenArray.TryGet(entryId, out string[] readArrayAgain));
        Assert.Equal(["one", "two"], readArrayAgain);

        // Reader teardown marks reader handle stale immediately while publisher remains live.
        readerOpen = false;
        readerScope.Dispose();
        Assert.False(frozenList.IsFrozen);
        Assert.Equal(0, frozenList.Count);
        Assert.Empty(frozenList.Ids);
        Assert.False(frozenList.TryGet(entryId, out _));

        // Fresh reader sees live data until publisher teardown marks the frozen snapshot stale.
        using var secondReaderScope = new TeardownScope();
        var secondReader = hub.CreateTransaction(
            "org.reader2.mod",
            secondReaderScope,
            static () => true
        );
        IRegistry<NamespacedId, IReadOnlyList<string>> liveHandle = secondReader.Read(listKey);
        Assert.Equal(1, liveHandle.Count);

        publisherOpen = false;
        publisherScope.Dispose();
        Assert.False(liveHandle.IsFrozen);
        Assert.Equal(0, liveHandle.Count);
        Assert.Empty(liveHandle.Ids);
        Assert.False(liveHandle.TryGet(entryId, out _));
        Assert.Equal(PortStatus.Stale, listCatalog.Register(entryId, mutableList));
        Assert.Equal(0, listCatalog.Count);
    }

    private sealed record RecordWithMutableList(List<string> Tags);

    private readonly record struct StructWithMutableList(List<string> Tags);

    [Fact]
    public void NestedMutableRecordsStructsAndCaseInsensitiveComparersAreIsolatedAndPreserved()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.example.mod", scope, static () => true);

        var recKey = new RegistryKey<RecordWithMutableList>(
            new NamespacedId("org.example.mod", "records")
        );
        var structKey = new RegistryKey<StructWithMutableList>(
            new NamespacedId("org.example.mod", "structs")
        );
        var dictKey = new RegistryKey<Dictionary<string, int>>(
            new NamespacedId("org.example.mod", "dicts")
        );
        var setKey = new RegistryKey<HashSet<string>>(new NamespacedId("org.example.mod", "sets"));
        var invalidKey = new RegistryKey<Action>(new NamespacedId("org.example.mod", "actions"));
        var id = new NamespacedId("org.example.mod", "entry");

        var recTags = new List<string> { "one" };
        var structTags = new List<string> { "alpha" };
        var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Key"] = 42 };
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Key" };

        Assert.Equal(PortStatus.Ready, tx.Define(recKey).Register(id, new(recTags)));
        Assert.Equal(PortStatus.Ready, tx.Define(structKey).Register(id, new(structTags)));
        Assert.Equal(PortStatus.Ready, tx.Define(dictKey).Register(id, dict));
        Assert.Equal(PortStatus.Ready, tx.Define(setKey).Register(id, set));
        Assert.Equal(PortStatus.Invalid, tx.Define(invalidKey).Register(id, static () => { }));

        recTags.Add("publisher-before");
        structTags.Add("publisher-before");
        dict["Other"] = 99;
        tx.Publish();
        recTags.Add("publisher-after");
        structTags.Add("publisher-after");

        IRegistry<NamespacedId, RecordWithMutableList> frozenRec = tx.Read(recKey);
        Assert.True(frozenRec.TryGet(id, out RecordWithMutableList readRec));
        Assert.Equal(["one"], readRec.Tags);
        readRec.Tags.Add("reader-tampered");
        Assert.True(frozenRec.TryGet(id, out RecordWithMutableList readRec2));
        Assert.Equal(["one"], readRec2.Tags);

        IRegistry<NamespacedId, StructWithMutableList> frozenStruct = tx.Read(structKey);
        Assert.True(frozenStruct.TryGet(id, out StructWithMutableList readStruct));
        Assert.Equal(["alpha"], readStruct.Tags);
        readStruct.Tags.Add("reader-tampered");
        Assert.True(frozenStruct.TryGet(id, out StructWithMutableList readStruct2));
        Assert.Equal(["alpha"], readStruct2.Tags);

        Assert.True(tx.Read(dictKey).TryGet(id, out Dictionary<string, int> readDict));
        Assert.True(readDict.TryGetValue("key", out int val));
        Assert.Equal(42, val);
        Assert.False(readDict.ContainsKey("other"));

        Assert.True(tx.Read(setKey).TryGet(id, out HashSet<string> readSet));
        Assert.Contains("key", readSet);
    }

    [Fact]
    public void WarmRegistryReadAllocatesZeroBytesAcrossTenThousandCalls()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.example.mod", scope, static () => true);
        var key = new RegistryKey<int>(new NamespacedId("org.example.mod", "hot"));
        var id = new NamespacedId("org.example.mod", "one");
        tx.Define(key).Register(id, 7);
        tx.Publish();

        for (int i = 0; i < 32; i++)
        {
            Assert.True(tx.Read(key).TryGet(id, out _));
        }

        int sum = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            IRegistry<NamespacedId, int> view = tx.Read(key);
            if (view.IsFrozen && view.TryGet(id, out int v))
            {
                sum += v;
            }
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(70_000, sum);
        Assert.Equal(0L, allocated);
    }

    private sealed record RecursiveLink(string Name, RecursiveLink? Next);

    private sealed class ToggleStringComparer : IEqualityComparer<string>
    {
        internal bool IgnoreCase { get; set; } = true;

        public bool Equals(string? x, string? y) =>
            string.Equals(
                x,
                y,
                IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
            );

        public int GetHashCode(string obj) => 0;
    }

    private sealed class ToggleOrderComparer : IComparer<string>
    {
        internal bool IgnoreCase { get; set; } = true;

        public int Compare(string? x, string? y) =>
            StringComparer
                .FromComparison(
                    IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
                )
                .Compare(x, y);
    }

    [Fact]
    public void RecursiveTypesMultiDimArraysCustomComparersAndSortedReadOnlyDictsAreHandledSafely()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.example.mod", scope, static () => true);
        var id = new NamespacedId("org.example.mod", "entry");

        // 1. Recursive record type must never stack overflow.
        var linkKey = new RegistryKey<RecursiveLink>(new NamespacedId("org.example.mod", "links"));
        IContentRegistry<RecursiveLink> linkReg = tx.Define(linkKey);
        Assert.Equal(PortStatus.Ready, linkReg.Register(id, new RecursiveLink("last", null)));
        Assert.Equal(
            PortStatus.Ready,
            linkReg.Register(
                new NamespacedId("org.example.mod", "chain"),
                new RecursiveLink("head", new RecursiveLink("tail", null))
            )
        );

        // 2. Multi-dimensional arrays are rejected before staging.
        var rectKey = new RegistryKey<Array>(new NamespacedId("org.example.mod", "rect"));
        Array rect = Array.CreateInstance(typeof(List<int>), 1, 1);
        rect.SetValue(new List<int> { 1 }, 0, 0);
        Assert.Equal(PortStatus.Invalid, tx.Define(rectKey).Register(id, rect));

        // 3. Stateful custom comparers are rejected before staging.
        var customDictKey = new RegistryKey<Dictionary<string, int>>(
            new NamespacedId("org.example.mod", "custom-dict")
        );
        var customSetKey = new RegistryKey<HashSet<string>>(
            new NamespacedId("org.example.mod", "custom-set")
        );
        var toggleEq = new ToggleStringComparer();
        Assert.Equal(
            PortStatus.Invalid,
            tx.Define(customDictKey)
                .Register(id, new Dictionary<string, int>(toggleEq) { ["Hello"] = 1 })
        );
        Assert.Equal(
            PortStatus.Invalid,
            tx.Define(customSetKey).Register(id, new HashSet<string>(toggleEq) { "Hello" })
        );

        // 4. ReadOnlyDictionary backed by SortedDictionary preserves sorted semantics; stateful comparer rejected.
        var sortedRoKey = new RegistryKey<ReadOnlyDictionary<int, string>>(
            new NamespacedId("org.example.mod", "sorted-ro")
        );
        var backingSorted = new SortedDictionary<int, string> { [2] = "two", [1] = "one" };
        Assert.Equal(
            PortStatus.Ready,
            tx.Define(sortedRoKey).Register(id, new ReadOnlyDictionary<int, string>(backingSorted))
        );
        var badSortedRoKey = new RegistryKey<ReadOnlyDictionary<string, int>>(
            new NamespacedId("org.example.mod", "bad-sorted-ro")
        );
        Assert.Equal(
            PortStatus.Invalid,
            tx.Define(badSortedRoKey)
                .Register(
                    id,
                    new ReadOnlyDictionary<string, int>(
                        new SortedDictionary<string, int>(new ToggleOrderComparer()) { ["A"] = 1 }
                    )
                )
        );

        backingSorted[3] = "mutated";
        tx.Publish();

        Assert.True(tx.Read(linkKey).TryGet(id, out RecursiveLink single));
        Assert.Equal("last", single.Name);
        Assert.Null(single.Next);

        Assert.True(tx.Read(sortedRoKey).TryGet(id, out ReadOnlyDictionary<int, string> roSorted));
        Assert.Equal(new[] { 1, 2 }, roSorted.Keys);
        Assert.Equal("one", roSorted[1]);
        Assert.False(roSorted.ContainsKey(3));
    }

    [Fact]
    public void ParallelFirstReadsAcrossSixtyFourCatalogsAreThreadSafe()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var publisher = hub.CreateTransaction("org.pub", scope, static () => true);
        var keys = new RegistryKey<int>[64];
        var itemId = new NamespacedId("org.pub", "v");
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i] = new RegistryKey<int>(new NamespacedId("org.pub", $"cat-{i}"));
            Assert.Equal(PortStatus.Ready, publisher.Define(keys[i]).Register(itemId, i * 10));
        }

        publisher.Publish();
        var reader = hub.CreateTransaction("org.reader", scope, static () => true);

        Parallel.For(
            0,
            keys.Length,
            new ParallelOptions { MaxDegreeOfParallelism = 8 },
            index =>
            {
                IRegistry<NamespacedId, int> view = reader.Read(keys[index]);
                Assert.True(view.TryGet(itemId, out int value));
                Assert.Equal(index * 10, value);
            }
        );
    }

    private sealed class SharedListCatalog(List<int> selected)
    {
        public readonly List<int> Selected = selected;
    }

    [Fact]
    public void CurrentCultureComparersAndSharedListUnderReadOnlyAndMutableFieldsArePreserved()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.example.mod", scope, static () => true);
        var id = new NamespacedId("org.example.mod", "entry");

        var ccDictKey = new RegistryKey<Dictionary<string, int>>(
            new NamespacedId("org.example.mod", "cc-dict")
        );
        var ccSetKey = new RegistryKey<HashSet<string>>(
            new NamespacedId("org.example.mod", "cc-set")
        );
        var sharedKey = new RegistryKey<SortedDictionary<string, object>>(
            new NamespacedId("org.example.mod", "shared-graph")
        );

        var ccDict = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase)
        {
            ["Hello"] = 7,
        };
        var ccSet = new HashSet<string>(StringComparer.CurrentCulture) { "Exact" };
        var sharedItems = new List<int> { 3, 8 };
        var sharedGraph = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["all"] = sharedItems,
            ["selected"] = new SharedListCatalog(sharedItems),
        };

        Assert.Equal(PortStatus.Ready, tx.Define(ccDictKey).Register(id, ccDict));
        Assert.Equal(PortStatus.Ready, tx.Define(ccSetKey).Register(id, ccSet));
        Assert.Equal(PortStatus.Ready, tx.Define(sharedKey).Register(id, sharedGraph));

        sharedItems.Add(99);
        tx.Publish();

        Assert.True(tx.Read(ccDictKey).TryGet(id, out Dictionary<string, int> readCcDict));
        Assert.True(readCcDict.TryGetValue("hello", out int ccVal));
        Assert.Equal(7, ccVal);

        Assert.True(tx.Read(ccSetKey).TryGet(id, out HashSet<string> readCcSet));
        Assert.Contains("Exact", readCcSet);

        Assert.True(tx.Read(sharedKey).TryGet(id, out SortedDictionary<string, object> readGraph));
        Assert.Equal([3, 8], Assert.IsAssignableFrom<IReadOnlyList<int>>(readGraph["all"]));
        SharedListCatalog readCatalog = Assert.IsType<SharedListCatalog>(readGraph["selected"]);
        Assert.Equal([3, 8], readCatalog.Selected);
        readCatalog.Selected.Add(77);

        Assert.True(tx.Read(sharedKey).TryGet(id, out SortedDictionary<string, object> readGraph2));
        Assert.Equal([3, 8], Assert.IsType<SharedListCatalog>(readGraph2["selected"]).Selected);
    }
}
