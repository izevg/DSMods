using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using DojinshiShop.ModsBase.Domain.Sdk;
using DojinshiShop.ModsBase.Domain.Sdk.Content;
using DojinshiShop.ModsBase.Domain.Sdk.Registries;
using DojinshiShop.ModsBase.Domain.Sdk.Shop;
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
        var directFirstKey = new RegistryKey<SortedDictionary<string, object>>(
            new NamespacedId("org.example.mod", "shared-direct-first")
        );
        var mutableFirstKey = new RegistryKey<SortedDictionary<string, object>>(
            new NamespacedId("org.example.mod", "shared-mutable-first")
        );

        var ccDict = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase)
        {
            ["Hello"] = 7,
        };
        var ccSet = new HashSet<string>(StringComparer.CurrentCulture) { "Exact" };
        var sharedDirectFirst = new List<int> { 3, 8 };
        var directFirstGraph = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["a_all"] = sharedDirectFirst,
            ["z_selected"] = new SharedListCatalog(sharedDirectFirst),
        };
        var sharedMutableFirst = new List<int> { 3, 8 };
        var mutableFirstGraph = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["a_selected"] = new SharedListCatalog(sharedMutableFirst),
            ["z_all"] = sharedMutableFirst,
        };

        Assert.Equal(PortStatus.Ready, tx.Define(ccDictKey).Register(id, ccDict));
        Assert.Equal(PortStatus.Ready, tx.Define(ccSetKey).Register(id, ccSet));
        Assert.Equal(PortStatus.Ready, tx.Define(directFirstKey).Register(id, directFirstGraph));
        Assert.Equal(PortStatus.Ready, tx.Define(mutableFirstKey).Register(id, mutableFirstGraph));

        sharedDirectFirst.Add(99);
        sharedMutableFirst.Add(99);
        tx.Publish();

        Assert.True(tx.Read(ccDictKey).TryGet(id, out Dictionary<string, int> readCcDict));
        Assert.True(readCcDict.TryGetValue("hello", out int ccVal));
        Assert.Equal(7, ccVal);

        Assert.True(tx.Read(ccSetKey).TryGet(id, out HashSet<string> readCcSet));
        Assert.Contains("Exact", readCcSet);

        VerifySharedListGraph(tx.Read(directFirstKey), id, "a_all", "z_selected");
        VerifySharedListGraph(tx.Read(mutableFirstKey), id, "z_all", "a_selected");
    }

    private static void VerifySharedListGraph(
        IRegistry<NamespacedId, SortedDictionary<string, object>> registry,
        NamespacedId id,
        string directKey,
        string catalogKey
    )
    {
        Assert.True(registry.TryGet(id, out SortedDictionary<string, object> readGraph));
        IReadOnlyList<int> directView = Assert.IsAssignableFrom<IReadOnlyList<int>>(
            readGraph[directKey]
        );
        SharedListCatalog readCatalog = Assert.IsType<SharedListCatalog>(readGraph[catalogKey]);

        Assert.NotSame(readCatalog.Selected, directView);
        Assert.False(directView is List<int>);
        Assert.False(directView is IList<int> typedList && !typedList.IsReadOnly);
        Assert.False(directView is IList rawList && !rawList.IsReadOnly);
        Assert.Equal(2, directView.Count);
        Assert.Equal([3, 8], directView);
        Assert.Equal([3, 8], readCatalog.Selected);

        readCatalog.Selected.Add(77);

        Assert.Equal(2, directView.Count);
        Assert.Equal([3, 8], directView);
        Assert.Equal([3, 8], Assert.IsAssignableFrom<IReadOnlyList<int>>(readGraph[directKey]));

        Assert.True(registry.TryGet(id, out SortedDictionary<string, object> readGraph2));
        Assert.Equal([3, 8], Assert.IsAssignableFrom<IReadOnlyList<int>>(readGraph2[directKey]));
        Assert.Equal([3, 8], Assert.IsType<SharedListCatalog>(readGraph2[catalogKey]).Selected);
    }

    [Fact]
    public void FrozenViewsExposeIndependentSyncRootAcrossTwoReaders()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var publisher = hub.CreateTransaction("org.pub", scope, static () => true);
        var entryId = new NamespacedId("org.pub", "entry");

        var roListKey = new RegistryKey<IReadOnlyList<int>>(new NamespacedId("org.pub", "ro-list"));
        var roArrayKey = new RegistryKey<IReadOnlyList<int>>(
            new NamespacedId("org.pub", "ro-array")
        );
        var roWrapKey = new RegistryKey<IReadOnlyList<int>>(new NamespacedId("org.pub", "ro-wrap"));
        var roDictKey = new RegistryKey<IReadOnlyDictionary<string, int>>(
            new NamespacedId("org.pub", "ro-dict")
        );
        var tillKey = new RegistryKey<TillOrder>(new NamespacedId("org.pub", "till-order"));

        Assert.Equal(
            PortStatus.Ready,
            publisher.Define(roListKey).Register(entryId, new List<int> { 1, 2 })
        );
        Assert.Equal(
            PortStatus.Ready,
            publisher.Define(roArrayKey).Register(entryId, new[] { 1, 2 })
        );
        Assert.Equal(
            PortStatus.Ready,
            publisher.Define(roWrapKey).Register(entryId, Array.AsReadOnly(new[] { 1, 2 }))
        );
        Assert.Equal(
            PortStatus.Ready,
            publisher
                .Define(roDictKey)
                .Register(
                    entryId,
                    new Dictionary<string, int>(StringComparer.Ordinal) { ["a"] = 10, ["b"] = 20 }
                )
        );
        Assert.Equal(
            PortStatus.Ready,
            publisher.Define(tillKey).Register(entryId, new TillOrder([1000, 5000]))
        );

        publisher.Publish();

        var reader1 = hub.CreateTransaction("org.reader1", scope, static () => true);
        var reader2 = hub.CreateTransaction("org.reader2", scope, static () => true);

        VerifyFrozenListAcrossReaders(reader1, reader2, roListKey, entryId);
        VerifyFrozenListAcrossReaders(reader1, reader2, roArrayKey, entryId);
        VerifyFrozenListAcrossReaders(reader1, reader2, roWrapKey, entryId);

        Assert.True(reader1.Read(tillKey).TryGet(entryId, out TillOrder order1));
        Assert.True(reader2.Read(tillKey).TryGet(entryId, out TillOrder order2));
        AssertSyncRootIsIndependent(order1.Denominations);
        Assert.Equal([1000, 5000], order2.Denominations);

        Assert.True(
            reader1.Read(roDictKey).TryGet(entryId, out IReadOnlyDictionary<string, int> dict1)
        );
        Assert.True(
            reader2.Read(roDictKey).TryGet(entryId, out IReadOnlyDictionary<string, int> dict2)
        );
        AssertSyncRootIsIndependent(dict1);
        AssertSyncRootIsIndependent(dict1.Keys);
        AssertSyncRootIsIndependent(dict1.Values);
        Assert.Equal(10, dict2["a"]);
        Assert.Equal(20, dict2["b"]);
    }

    private static void VerifyFrozenListAcrossReaders(
        RegistryHub.RegistryTransaction reader1,
        RegistryHub.RegistryTransaction reader2,
        RegistryKey<IReadOnlyList<int>> key,
        NamespacedId entryId
    )
    {
        IRegistry<NamespacedId, IReadOnlyList<int>> reg1 = reader1.Read(key);
        IRegistry<NamespacedId, IReadOnlyList<int>> reg2 = reader2.Read(key);
        AssertSyncRootIsIndependent(reg1.Ids);
        Assert.Equal([entryId], reg2.Ids);
        Assert.True(reg1.TryGet(entryId, out IReadOnlyList<int> list1));
        AssertSyncRootIsIndependent(list1);
        Assert.True(reg2.TryGet(reg2.Ids[0], out IReadOnlyList<int> list2));
        Assert.Equal([1, 2], list2);
    }

    [Fact]
    public void ConcreteReadOnlyWrappersCloneBackingStoragePerReadAcrossTwoReaders()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var publisher = hub.CreateTransaction("org.pub", scope, static () => true);
        var entryId = new NamespacedId("org.pub", "entry");

        var bclListKey = new RegistryKey<ReadOnlyCollection<int>>(
            new NamespacedId("org.pub", "bcl-list")
        );
        var bclDictKey = new RegistryKey<ReadOnlyDictionary<string, int>>(
            new NamespacedId("org.pub", "bcl-dict")
        );

        Assert.Equal(
            PortStatus.Ready,
            publisher.Define(bclListKey).Register(entryId, new ReadOnlyCollection<int>([1, 2]))
        );
        Assert.Equal(
            PortStatus.Ready,
            publisher
                .Define(bclDictKey)
                .Register(
                    entryId,
                    new ReadOnlyDictionary<string, int>(
                        new Dictionary<string, int>(StringComparer.Ordinal) { ["a"] = 10 }
                    )
                )
        );

        publisher.Publish();

        var reader1 = hub.CreateTransaction("org.reader1", scope, static () => true);
        var reader2 = hub.CreateTransaction("org.reader2", scope, static () => true);

        Assert.True(reader1.Read(bclListKey).TryGet(entryId, out ReadOnlyCollection<int> bclList1));
        if (((ICollection)bclList1).SyncRoot is IList mutableBclList)
        {
            mutableBclList[0] = 44;
        }

        Assert.True(reader2.Read(bclListKey).TryGet(entryId, out ReadOnlyCollection<int> bclList2));
        Assert.Equal<int>([1, 2], bclList2);

        Assert.True(
            reader1.Read(bclDictKey).TryGet(entryId, out ReadOnlyDictionary<string, int> bclDict1)
        );
        if (((ICollection)bclDict1).SyncRoot is IDictionary mutableBclDict)
        {
            mutableBclDict["a"] = 999;
        }

        Assert.True(
            reader2.Read(bclDictKey).TryGet(entryId, out ReadOnlyDictionary<string, int> bclDict2)
        );
        Assert.Equal(10, bclDict2["a"]);
    }

    private static void AssertSyncRootIsIndependent(object view)
    {
        ICollection collection = Assert.IsAssignableFrom<ICollection>(view);
        object syncRoot = collection.SyncRoot;
        Assert.NotNull(syncRoot);
        Assert.NotSame(view, syncRoot);
        Assert.False(syncRoot is Array);
        Assert.False(syncRoot is IList);
        Assert.False(syncRoot is IDictionary);
        Assert.False(syncRoot is ICollection);
    }

    [Fact]
    public void NativePointerTypesAreRejectedDirectAndNestedBeforeStaging()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.example.mod", scope, static () => true);
        var id = new NamespacedId("org.example.mod", "ptr");

        var intPtrKey = new RegistryKey<IntPtr>(new NamespacedId("org.example.mod", "intptr"));
        var uintPtrKey = new RegistryKey<UIntPtr>(new NamespacedId("org.example.mod", "uintptr"));
        var listPtrKey = new RegistryKey<List<UIntPtr>>(
            new NamespacedId("org.example.mod", "list-uintptr")
        );
        var arrayPtrKey = new RegistryKey<IntPtr[]>(
            new NamespacedId("org.example.mod", "array-intptr")
        );

        IContentRegistry<IntPtr> intPtrReg = tx.Define(intPtrKey);
        IContentRegistry<UIntPtr> uintPtrReg = tx.Define(uintPtrKey);
        IContentRegistry<List<UIntPtr>> listPtrReg = tx.Define(listPtrKey);
        IContentRegistry<IntPtr[]> arrayPtrReg = tx.Define(arrayPtrKey);

        Assert.Equal(PortStatus.Invalid, intPtrReg.Register(id, new IntPtr(42)));
        Assert.Equal(PortStatus.Invalid, uintPtrReg.Register(id, new UIntPtr(42)));
        Assert.Equal(PortStatus.Invalid, listPtrReg.Register(id, [new UIntPtr(7)]));
        Assert.Equal(PortStatus.Invalid, arrayPtrReg.Register(id, [new IntPtr(7)]));

        Assert.Equal(0, intPtrReg.Count);
        Assert.Equal(0, uintPtrReg.Count);
        Assert.Equal(0, listPtrReg.Count);
        Assert.Equal(0, arrayPtrReg.Count);

        tx.Publish();
        Assert.Equal(0, tx.Read(intPtrKey).Count);
        Assert.Equal(0, tx.Read(uintPtrKey).Count);
        Assert.Equal(0, tx.Read(listPtrKey).Count);
        Assert.Equal(0, tx.Read(arrayPtrKey).Count);
    }

    [Fact]
    public void SharedDiamondDagDictionariesPreserveLinearCopyCountWithoutExponentialExpansion()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.dag.mod", scope, static () => true);
        var id = new NamespacedId("org.dag.mod", "root");

        var dictKey = new RegistryKey<Dictionary<string, IDictionary>>(
            new NamespacedId("org.dag.mod", "dict-dag")
        );
        var roDictKey = new RegistryKey<ReadOnlyDictionary<string, IDictionary>>(
            new NamespacedId("org.dag.mod", "ro-dict-dag")
        );

        var dictRoot = new Dictionary<string, IDictionary>(StringComparer.Ordinal);
        var roRoot = new ReadOnlyDictionary<string, IDictionary>(
            new Dictionary<string, IDictionary>(StringComparer.Ordinal)
        );
        for (int i = 0; i < 8; i++)
        {
            dictRoot = new Dictionary<string, IDictionary>(StringComparer.Ordinal)
            {
                ["left"] = dictRoot,
                ["right"] = dictRoot,
            };
            roRoot = new ReadOnlyDictionary<string, IDictionary>(
                new Dictionary<string, IDictionary>(StringComparer.Ordinal)
                {
                    ["left"] = roRoot,
                    ["right"] = roRoot,
                }
            );
        }

        IContentRegistry<Dictionary<string, IDictionary>> dictReg = tx.Define(dictKey);
        IContentRegistry<ReadOnlyDictionary<string, IDictionary>> roReg = tx.Define(roDictKey);
        Assert.Equal(PortStatus.Ready, dictReg.Register(id, dictRoot));
        Assert.Equal(PortStatus.Ready, roReg.Register(id, roRoot));

        Assert.True(dictReg.TryGet(id, out Dictionary<string, IDictionary> stagedDict));
        Assert.Equal(9, CountDistinctDictionaries(stagedDict));
        Assert.NotSame(dictRoot, stagedDict);

        Assert.True(roReg.TryGet(id, out ReadOnlyDictionary<string, IDictionary> stagedRo));
        Assert.Equal(9, CountDistinctDictionaries(stagedRo));
        Assert.NotSame(roRoot, stagedRo);

        tx.Publish();
        Assert.True(tx.Read(dictKey).TryGet(id, out Dictionary<string, IDictionary> frozenDict));
        Assert.Equal(9, CountDistinctDictionaries(frozenDict));
        Assert.True(
            tx.Read(roDictKey).TryGet(id, out ReadOnlyDictionary<string, IDictionary> frozenRo)
        );
        Assert.Equal(9, CountDistinctDictionaries(frozenRo));
    }

    private static int CountDistinctDictionaries(IDictionary root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<IDictionary>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            IDictionary current = stack.Pop();
            if (!seen.Add(current))
            {
                continue;
            }

            if (current.Contains("left") && current.Contains("right"))
            {
                Assert.Same(current["left"], current["right"]);
                stack.Push((IDictionary)current["left"]!);
                stack.Push((IDictionary)current["right"]!);
            }
        }

        return seen.Count;
    }

    [Fact]
    public void SelfReferentialReadOnlyCollectionOfIListTerminatesAndClonesCleanly()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.cycle.mod", scope, static () => true);
        var key = new RegistryKey<ReadOnlyCollection<IList>>(
            new NamespacedId("org.cycle.mod", "self")
        );
        var id = new NamespacedId("org.cycle.mod", "loop");

        var backing = new IList[1];
        var self = new ReadOnlyCollection<IList>(backing);
        backing[0] = self;

        IContentRegistry<ReadOnlyCollection<IList>> reg = tx.Define(key);
        Assert.Equal(PortStatus.Ready, reg.Register(id, self));
        Assert.True(reg.TryGet(id, out ReadOnlyCollection<IList> staged));
        Assert.NotSame(self, staged);
        Assert.Same(staged, staged[0]);

        tx.Publish();
        Assert.True(tx.Read(key).TryGet(id, out ReadOnlyCollection<IList> frozen));
        Assert.NotSame(self, frozen);
        Assert.Same(frozen, frozen[0]);
    }

    [Fact]
    public void WarmReadsOfFrozenTillOrderAndProductSpecAllocateZeroBytes()
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var publisher = hub.CreateTransaction("org.pub", scope, static () => true);
        var id = new NamespacedId("org.pub", "item");
        var tag = new NamespacedId("org.pub", "tag");

        var tillKey = new RegistryKey<TillOrder>(new NamespacedId("org.pub", "till"));
        var specKey = new RegistryKey<ProductSpec>(new NamespacedId("org.pub", "products"));
        var spec = new ProductSpec(
            new TextRef(id, "Title"),
            new TextRef(id, "Circle"),
            GoodsFormat.Doujin,
            Heat: 1,
            PriceYen: 1200,
            WholesaleYen: 700,
            Tags: [tag],
            Quality: 3,
            Hype: 2,
            Limited: false,
            Distributor: id,
            Presentation: id
        );

        Assert.Equal(
            PortStatus.Ready,
            publisher.Define(tillKey).Register(id, new TillOrder([1000, 5000]))
        );
        Assert.Equal(PortStatus.Ready, publisher.Define(specKey).Register(id, spec));
        publisher.Publish();

        var reader = hub.CreateTransaction("org.reader", scope, static () => true);
        for (int i = 0; i < 1_000; i++)
        {
            Assert.True(reader.Read(tillKey).TryGet(id, out _));
            Assert.True(reader.Read(specKey).TryGet(id, out _));
        }

        long tillSum = 0;
        long beforeTill = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            if (reader.Read(tillKey).TryGet(id, out TillOrder order))
            {
                tillSum += order.Denominations[0] + order.Denominations[1];
            }
        }

        long tillAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeTill;

        long specSum = 0;
        long beforeSpec = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            if (reader.Read(specKey).TryGet(id, out ProductSpec readSpec))
            {
                specSum += readSpec.PriceYen + readSpec.Tags.Count;
            }
        }

        long specAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeSpec;

        Assert.Equal(60_000_000L, tillSum);
        Assert.Equal(0L, tillAllocated);
        Assert.Equal(12_010_000L, specSum);
        Assert.Equal(0L, specAllocated);
    }

    private sealed class DictionaryRowHolder(
        List<int> selected,
        Dictionary<string, IReadOnlyList<int>> data
    )
    {
        public readonly List<int> Selected = selected;
        public readonly Dictionary<string, IReadOnlyList<int>> Data = data;
    }

    private sealed class SortedRowHolder(
        List<int> selected,
        SortedDictionary<string, IReadOnlyList<int>> data
    )
    {
        public readonly List<int> Selected = selected;
        public readonly SortedDictionary<string, IReadOnlyList<int>> Data = data;
    }

    [Theory]
    [InlineData("a_selected", "z_all")]
    [InlineData("z_selected", "a_all")]
    public void SharedConcreteDictionariesUnderMutableAndFrozenPathsIsolateNestedListsInBothOrders(
        string holderKey,
        string directKey
    )
    {
        var hub = new RegistryHub();
        using var scope = new TeardownScope();
        var tx = hub.CreateTransaction("org.nested.mod", scope, static () => true);
        var id = new NamespacedId("org.nested.mod", "entry");

        var dictGraphKey = new RegistryKey<SortedDictionary<string, object>>(
            new NamespacedId("org.nested.mod", $"dict-{holderKey}")
        );
        var sortedGraphKey = new RegistryKey<SortedDictionary<string, object>>(
            new NamespacedId("org.nested.mod", $"sorted-{holderKey}")
        );

        var dictList = new List<int> { 3, 8 };
        var dictRow = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal)
        {
            ["all"] = dictList,
        };
        var dictGraph = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            [holderKey] = new DictionaryRowHolder(dictList, dictRow),
            [directKey] = new List<Dictionary<string, IReadOnlyList<int>>> { dictRow },
        };

        var sortedList = new List<int> { 3, 8 };
        var sortedRow = new SortedDictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal)
        {
            ["all"] = sortedList,
        };
        var sortedGraph = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            [holderKey] = new SortedRowHolder(sortedList, sortedRow),
            [directKey] = new List<SortedDictionary<string, IReadOnlyList<int>>> { sortedRow },
        };

        Assert.Equal(PortStatus.Ready, tx.Define(dictGraphKey).Register(id, dictGraph));
        Assert.Equal(PortStatus.Ready, tx.Define(sortedGraphKey).Register(id, sortedGraph));
        tx.Publish();

        Assert.True(
            tx.Read(dictGraphKey).TryGet(id, out SortedDictionary<string, object> readDictGraph)
        );
        var directDictRows = Assert.IsAssignableFrom<
            IReadOnlyList<Dictionary<string, IReadOnlyList<int>>>
        >(readDictGraph[directKey]);
        IReadOnlyList<int> directDictList = directDictRows[0]["all"];
        var readDictHolder = Assert.IsType<DictionaryRowHolder>(readDictGraph[holderKey]);
        AssertIsolatedNestedFrozenList(directDictList, readDictHolder.Selected);

        Assert.True(
            tx.Read(sortedGraphKey).TryGet(id, out SortedDictionary<string, object> readSortedGraph)
        );
        var directSortedRows = Assert.IsAssignableFrom<
            IReadOnlyList<SortedDictionary<string, IReadOnlyList<int>>>
        >(readSortedGraph[directKey]);
        IReadOnlyList<int> directSortedList = directSortedRows[0]["all"];
        var readSortedHolder = Assert.IsType<SortedRowHolder>(readSortedGraph[holderKey]);
        AssertIsolatedNestedFrozenList(directSortedList, readSortedHolder.Selected);
    }

    private static void AssertIsolatedNestedFrozenList(
        IReadOnlyList<int> direct,
        List<int> selected
    )
    {
        Assert.NotSame(selected, direct);
        Assert.False(direct is List<int>);
        Assert.False(direct is IList<int> typedList && !typedList.IsReadOnly);
        Assert.False(direct is IList rawList && !rawList.IsReadOnly);
        AssertSyncRootIsIndependent(direct);
        Assert.Equal([3, 8], direct);

        selected.Add(77);

        Assert.Equal(2, direct.Count);
        Assert.Equal([3, 8], direct);
    }
}
