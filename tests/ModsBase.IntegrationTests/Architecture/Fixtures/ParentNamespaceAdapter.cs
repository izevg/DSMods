namespace ArchitectureFixtures.ApplicationBoundary
{
    public sealed class NativeAdapter;
}

namespace ArchitectureFixtures.ApplicationBoundary.Application
{
    public sealed class InvalidPolicy
    {
        public NativeAdapter Dependency { get; } = new();
    }
}
