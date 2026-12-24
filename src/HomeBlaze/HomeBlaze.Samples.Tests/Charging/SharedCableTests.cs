using HomeBlaze.Samples.Charging;

namespace HomeBlaze.Samples.Tests.Charging;

public class SharedCableTests
{
    [Fact]
    public void WhenOneCarCharges_ThenItGetsTheWholeCable()
    {
        // Act & Assert
        Assert.Equal([16m], SharedCable.GetCurrents(16m, [16]));
    }

    [Fact]
    public void WhenTwoCarsCharge_ThenTheySplitTheCableEvenly()
    {
        // Act & Assert
        Assert.Equal([8m, 8m], SharedCable.GetCurrents(16m, [16, 16]));
    }

    [Fact]
    public void WhenAChargerIsSetBelowItsShare_ThenTheOtherOnesGetTheRest()
    {
        // Act & Assert
        Assert.Equal([6m, 10m], SharedCable.GetCurrents(16m, [6, 16]));
        Assert.Equal([10m, 6m], SharedCable.GetCurrents(16m, [16, 6]));
        Assert.Equal([12m, 8m, 12m], SharedCable.GetCurrents(32m, [16, 8, 16]));
    }

    [Fact]
    public void WhenAllChargersAreSetBelowTheirShare_ThenTheRestIsNotUsed()
    {
        // Act & Assert
        Assert.Equal([6m, 7m], SharedCable.GetCurrents(16m, [6, 7]));
    }

    [Fact]
    public void WhenNotAllCarsGetTheLowestCurrent_ThenTheFirstOnesCharge()
    {
        // Act & Assert
        Assert.Equal([8m, 8m, 0m], SharedCable.GetCurrents(16m, [16, 16, 16]));
    }

    [Fact]
    public void WhenTheChargersShareNoCable_ThenEachHasItsOwnMaximum()
    {
        // Act & Assert
        Assert.Equal([16m, 10m], SharedCable.GetCurrents(null, [16, 10]));
    }
}
