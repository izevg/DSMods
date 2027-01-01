using System;
using DojinshiShop.ModsBase.Runtime.Isolation;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Isolation;

public sealed class SaveDirectoryLeaseTests
{
    [Fact]
    public void ASecondAssignmentFaultRestoresBothGlobalsEvenWhenTheSecondSetterAlreadyWrote()
    {
        const string staged = "isolated";
        string? save = "previous-save";
        string? profile = "previous-profile";
        var error = new InvalidOperationException("profile assignment failed");
        var saveField = new SaveDirectoryLease.Binding(() => save, next => save = next);
        var profileField = new SaveDirectoryLease.Binding(
            () => profile,
            next => AssignProfile(ref profile, next, staged, error)
        );

        Exception observed = Assert.Throws<InvalidOperationException>(() =>
            SaveDirectoryLease.Acquire(staged, saveField, profileField, static () => { })
        );

        Assert.Same(error, observed);
        Assert.Equal("previous-save", save);
        Assert.Equal("previous-profile", profile);
    }

    private static void AssignProfile(
        ref string? profile,
        string? next,
        string staged,
        Exception error
    )
    {
        profile = next;
        if (string.Equals(next, staged, StringComparison.Ordinal))
        {
            throw error;
        }
    }
}
