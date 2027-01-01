namespace ArchitectureFixtures.CounterTapestry
{
    public sealed class Roll;
}

namespace ArchitectureFixtures.CounterGoodsLayout
{
    public sealed class Checkout
    {
        [System.Diagnostics.CodeAnalysis.SuppressMessage(
            "Design",
            "CA1051",
            Justification = "Negative metadata fixture with a dependency in a field signature."
        )]
        public CounterTapestry.Roll? Roll;
    }
}
