using AionDpsMeter.Services.PacketProcessing.Processors;
using AionDpsMeter.Services.PacketProcessing.Routing;
using AionDpsMeter.Services.Services.Entity;

namespace AionDpsMeter.Tests;

// aion2-overlay fork: summon packets captured on 19.12, after the game update of 16.12
public sealed class MobPacketProcessorTests
{
    private static EntityTracker Run(string hex)
    {
        var entities = new EntityTracker();
        new MobPacketProcessor(entities).Process(new Packet { Data = Convert.FromHexString(hex) });
        return entities;
    }

    [Fact]
    public void SummonWithoutOwnerNameGetsItsOwner()
    {
        var entities = Run("c7014136f3e7095f0000000021912c004002c42745c6ca394e46000019c34d28b143f5fb01f7bb01f7bb010313000003130000000000000000000000000000982e020064000000f04902000100000000000000a086010000000000105c0c00010101110181969800ffffffffffffffff8075d52abb030000f3e7090102c42745c6ca394e46000019c30702068d0700004802000000001d0508535045435452554d01000000000000000000000000000000000002cd009a110000d000bf0100002d00000000");

        Assert.Equal(1933, entities.GetSummonOwner(160755));
    }

    [Fact]
    public void SummonWithOwnerNameGetsItsRealOwner()
    {
        // The owner name "SonOfGun" comes after the 2 new bytes; reading them after the name gave owner 2602503938.
        var entities = Run("d1014136ff9d055f0000000109536f6e4f6647756e7ad4902c0040020f1f9bc5b91b1f4300707345a1e538437b83018cc9018cc901031300000313000000000000000000000000000030ff020064000000f04902000100000000000000a086010000000000105c0c00010101110181969800ffffffffffffffff8075d52abb030000ff9d0501020f1f9bc5b91b1f4300707345070206590800004802000000001d0508535045435452554d01000000000000000000000000000000000002cd00b20d0000d000c00100002d00000000");

        Assert.Equal(2137, entities.GetSummonOwner(85759));
    }

    [Fact]
    public void ShortSummonWithOwnerNameIsRead()
    {
        // This one ran out of bytes ("Need 4 bytes but only 1 remain") with the old order.
        var entities = Run("b0014136f2cb031f000000010b4c75636b79537069726974cb902c00400200fc37c600ac6e46000024c36e212643237601878a01878a01ea110000ea1100000000000000000000000000007056020064000000f04902000100000000000000a08601000000000064510a00010101110181969800ffffffffffffffff8075d52abb030000f2cb03010200fc37c600ac6e46000024c3070206453a000002cd00aa130000d000ef0100002d00000000");

        Assert.Equal(14917, entities.GetSummonOwner(58866));
    }
}
