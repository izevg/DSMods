namespace DojinshiShop.ZeroDay.Domain.ProtonPerf;

public static class RefreshCursor
{
    public static int AfterRemoval(int removedIndex)
    {
        // The next iteration increments before indexing, including after removing index zero.
        return removedIndex - 1;
    }
}
