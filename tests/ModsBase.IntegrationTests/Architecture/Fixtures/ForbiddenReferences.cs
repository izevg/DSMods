namespace ArchitectureFixtures.Forbidden;

public sealed class UnityField
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1051",
        Justification = "Negative metadata fixture with a dependency in a field signature."
    )]
    public UnityEngine.Vector3 Position;
}

public sealed class GameField
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1051",
        Justification = "Negative metadata fixture with a dependency in a field signature."
    )]
    public Hshop.Game.ShopGame? Shop;
}

public sealed class UrpField
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1051",
        Justification = "Negative metadata fixture with a dependency in a field signature."
    )]
    public UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset? Asset;
}
