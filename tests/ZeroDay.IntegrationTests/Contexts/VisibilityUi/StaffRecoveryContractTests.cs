using System.Runtime.CompilerServices;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using Hshop.Game.Depth;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

public sealed class StaffRecoveryContractTests
{
    [Fact]
    public void StaffRestockKeepsCopiesWhenNeitherSourceNorReplacementCanAcceptThem()
    {
        var staff = (StaffAgent)RuntimeHelpers.GetUninitializedObject(typeof(StaffAgent));
        staff.rs = StaffAgent.RState.ToSlot;
        staff.slot = null;
        staff.carrying = 5;
        staff.task = new RestockTask { productId = "book_1", qty = 5 };
        var recovery = (StaffRecovery)RuntimeHelpers.GetUninitializedObject(typeof(StaffRecovery));

        bool runOriginal = StaffRestock.Tick(staff, recovery, 0.016f);

        Assert.False(runOriginal);
        Assert.Equal(5, staff.carrying);
        Assert.Equal(StaffAgent.RState.ToSlot, staff.rs);
        Assert.Equal("book_1", staff.task.productId);
        Assert.Null(staff.slot);
    }
}
