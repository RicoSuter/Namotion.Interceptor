using Namotion.Matter.Clusters;

namespace Namotion.Matter.Tests.Clusters;

public class GeneratedTextTests
{
    [Fact]
    public void WhenFormattingNeighborTableStruct_ThenEveryFieldShowsInSpecificationUnits()
    {
        // Arrange
        var neighbor = new ThreadNetworkDiagnostics.NeighborTableStruct
        {
            ExtAddress = 7116339275010518382,
            Age = TimeSpan.FromSeconds(1454),
            Rloc16 = 27648,
            LinkFrameCounter = 1201,
            MleFrameCounter = 17,
            Lqi = 3,
            AverageRssi = -62,
            LastRssi = null,
            FrameErrorRate = 0,
            MessageErrorRate = 0,
            RxOnWhenIdle = true,
            FullThreadDevice = true,
            FullNetworkData = true,
            IsChild = false
        };

        // Act
        var text = neighbor.ToString();

        // Assert
        Assert.Equal(
            "{ExtAddress: 7116339275010518382, Age: 00:24:14, Rloc16: 27648, LinkFrameCounter: 1201, MleFrameCounter: 17, Lqi: 3, " +
            "AverageRssi: -62, LastRssi: null, FrameErrorRate: 0, MessageErrorRate: 0, RxOnWhenIdle: true, FullThreadDevice: true, " +
            "FullNetworkData: true, IsChild: false}",
            text);
    }

    [Fact]
    public void WhenOptionalFieldsAreAbsent_ThenTheyAreLeftOut()
    {
        // Arrange
        var paging = new Channel.ChannelPagingStruct();

        // Act
        var text = paging.ToString();

        // Assert
        Assert.Equal("{}", text);
    }

    [Fact]
    public void WhenOptionalNullableFieldIsPresentNull_ThenItShowsAsNull()
    {
        // Arrange
        var paging = new Channel.ChannelPagingStruct { PreviousToken = null };

        // Act
        var text = paging.ToString();

        // Assert
        Assert.Equal("{PreviousToken: null}", text);
    }

    [Fact]
    public void WhenFieldIsStruct_ThenItShowsThroughItsOwnText()
    {
        // Arrange
        var paging = new Channel.ChannelPagingStruct { NextToken = new Channel.PageTokenStruct { Limit = 10, After = "" } };

        // Act
        var text = paging.ToString();

        // Assert
        Assert.Equal("{NextToken: {Limit: 10, After: \"\"}}", text);
    }

    [Fact]
    public void WhenEnumValueHasNoName_ThenItShowsItsNumber()
    {
        // Arrange
        var appearance = new BasicInformation.ProductAppearanceStruct { Finish = (BasicInformation.ProductFinishEnum)99, PrimaryColor = BasicInformation.ColorEnum.Black };

        // Act
        var text = appearance.ToString();

        // Assert
        Assert.Equal("{Finish: 99, PrimaryColor: Black}", text);
    }

    [Fact]
    public void WhenFieldIsFlags_ThenItShowsTheNamesOfItsBits()
    {
        // Arrange
        var fault = new ValveConfigurationAndControl.ValveFaultEvent
        {
            ValveFault = ValveConfigurationAndControl.ValveFaultBitmap.GeneralFault | ValveConfigurationAndControl.ValveFaultBitmap.Blocked
        };

        // Act
        var text = fault.ToString();

        // Assert
        Assert.Equal("{ValveFault: GeneralFault, Blocked}", text);
    }

    [Fact]
    public void WhenFlagsHaveAnUnnamedBit_ThenTheyShowAsNumber()
    {
        // Arrange
        var fault = new ValveConfigurationAndControl.ValveFaultEvent
        {
            ValveFault = ValveConfigurationAndControl.ValveFaultBitmap.GeneralFault | (ValveConfigurationAndControl.ValveFaultBitmap)(1u << 6)
        };

        // Act
        var text = fault.ToString();

        // Assert
        Assert.Equal("{ValveFault: 65}", text);
    }

    [Fact]
    public void WhenFieldIsListOfStructs_ThenEachStructShowsThroughItsOwnText()
    {
        // Arrange
        var option = new DishwasherMode.ModeOptionStruct
        {
            Label = "Eco",
            Mode = 1,
            ModeTags =
            [
                new DishwasherMode.ModeTagStruct { Value = DishwasherMode.ModeTag.Auto },
                new DishwasherMode.ModeTagStruct { MfgCode = 0xFFF1, Value = (DishwasherMode.ModeTag)0x8000 }
            ]
        };

        // Act
        var text = option.ToString();

        // Assert
        Assert.Equal("{Label: \"Eco\", Mode: 1, ModeTags: [{Value: Auto}, {MfgCode: 65521, Value: 32768}]}", text);
    }

    [Fact]
    public void WhenFieldIsBytes_ThenOnlyItsLengthShows()
    {
        // Arrange
        var status = new DoorLock.GetCredentialStatusResponse
        {
            CredentialExists = true,
            UserIndex = 1,
            CreatorFabricIndex = null,
            LastModifiedFabricIndex = null,
            CredentialData = new byte[] { 0x31, 0x32, 0x33, 0x34 }
        };

        // Act
        var text = status.ToString();

        // Assert
        Assert.Equal("{CredentialExists: true, UserIndex: 1, CreatorFabricIndex: null, LastModifiedFabricIndex: null, CredentialData: [4 bytes]}", text);
    }

    [Fact]
    public void WhenPayloadIsRequest_ThenItHasNoFieldText()
    {
        // Arrange
        var request = new AccountLogin.LoginRequest { TempAccountIdentifier = "user", SetupPin = "12345678" };

        // Act
        var text = request.ToString();

        // Assert
        Assert.Equal(typeof(AccountLogin.LoginRequest).ToString(), text);
    }
}
