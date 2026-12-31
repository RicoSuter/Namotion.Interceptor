using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using HomeBlaze.Authorization.Tests;
using HomeBlaze.Components.Inputs;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authorization.Components.Tests;

/// <summary>Tests of the rule cards and their chip fields, rendered in the role editor.</summary>
public sealed class RuleCardTests : RoleEditorTestContext
{
    [Fact]
    public async Task WhenAValidPatternIsEntered_ThenItIsAddedAsAChip()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await EnterTextAsync(component, "role-edit-allow-rule-0", "rule-paths", " Devices/** ");

        // Assert
        Assert.Equal(["Devices/**"], GetChips(GetCards(component, "allow")[0], "rule-paths"));
        Assert.Equal(["Devices/**"], component.Instance.GetEditedRole().Allow[0].Paths.ToArray());
        Assert.True(component.Instance.IsValid);
    }

    [Fact]
    public async Task WhenAPathIsPicked_ThenItsPatternGoesIntoTheFieldAndTheAddButtonAddsItOnceEdited()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var dialogProvider = Render<MudDialogProvider>();
        var component = RenderEditor(role);
        var field = "[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths'] input";

        // Act: the click waits for the dialog to close.
        var browse = component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths'] button[aria-label='Browse Paths']")
            .ClickAsync(new MouseEventArgs());
        // The dialog renders only after the click handler yields, which a slow runner can delay.
        await dialogProvider.WaitForAssertionAsync(
            () => Assert.Single(dialogProvider.FindComponents<SubjectPathPickerDialog>()), TestTimeouts.Default);
        var listsMembers = dialogProvider.FindComponent<SubjectPathPickerDialog>().Instance.ListsPropertiesWithoutState;
        await dialogProvider.Find("[data-testid='subject-path-picker'] input").InputAsync(new ChangeEventArgs { Value = "/Devices/Child" });
        await dialogProvider.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync(new MouseEventArgs());
        await browse;

        // Assert
        Assert.True(listsMembers);
        Assert.Equal("Devices/Child/**", component.Find(field).GetAttribute("value"));
        Assert.Empty(GetChips(GetCards(component, "allow")[0], "rule-paths"));

        // Act
        await component.Find(field).InputAsync(new ChangeEventArgs { Value = "Devices/Child/*" });
        await component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths-add']").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal(["Devices/Child/*"], GetChips(GetCards(component, "allow")[0], "rule-paths"));
        Assert.Equal(["Devices/Child/*"], component.Instance.GetEditedRole().Allow[0].Paths.ToArray());
        Assert.True(string.IsNullOrEmpty(component.Find(field).GetAttribute("value")));
    }

    [Fact]
    public async Task WhenTextIsTypedIntoAFieldWithSuggestionsAndAddIsClicked_ThenItIsAdded()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        await TypeTextAsync(component, "role-edit-allow-rule-0", "rule-types", typeof(TestDevice).FullName!);

        // Act
        await component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-types-add']").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal([typeof(TestDevice).FullName!], GetChips(GetCards(component, "allow")[0], "rule-types"));
    }

    [Fact]
    public async Task WhenThePathFieldIsEmptyOrInvalid_ThenItsAddButtonIsDisabled()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        var add = "[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths-add']";
        var isDisabledWhenEmpty = component.Find(add).HasAttribute("disabled");

        // Act
        await TypeTextAsync(component, "role-edit-allow-rule-0", "rule-paths", "/Devices");
        var isDisabledWhenInvalid = component.Find(add).HasAttribute("disabled");
        await TypeTextAsync(component, "role-edit-allow-rule-0", "rule-paths", "Devices/**");

        // Assert
        Assert.True(isDisabledWhenEmpty);
        Assert.True(isDisabledWhenInvalid);
        Assert.False(component.Find(add).HasAttribute("disabled"));
    }

    [Fact]
    public async Task WhenAnInvalidPatternIsEntered_ThenItsErrorIsShownOnTheFieldAndItIsNotAdded()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await EnterTextAsync(component, "role-edit-allow-rule-0", "rule-paths", "/Devices");

        // Assert
        var field = component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths']");
        Assert.Contains("Path pattern '/Devices' starts with the path separator '/'; patterns start at the root, so remove the leading separator.", field.TextContent);
        Assert.Empty(GetChips(GetCards(component, "allow")[0], "rule-paths"));
        Assert.False(component.Instance.IsDirty);
    }

    [Fact]
    public void WhenALoadedPatternIsInvalid_ThenItIsShownAsAnErrorChipAndTheRoleIsInvalid()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Paths = ["Devices/**", "/Garden"], Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var chips = component.FindAll("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths-chip']");
        Assert.DoesNotContain("mud-chip-color-error", chips[0].ClassName);
        Assert.Contains("mud-chip-color-error", chips[1].ClassName);
        var tooltip = Assert.Single(component.FindComponent<RuleCard>().FindComponents<MudTooltip>());
        Assert.Equal("Path pattern '/Garden' starts with the path separator '/'; patterns start at the root, so remove the leading separator.", tooltip.Instance.Text);
        Assert.False(component.Instance.IsValid);
    }

    [Fact]
    public void WhenTheTagsFieldIsOpened_ThenOptInTagsAreMarked()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var card = GetCards(component, "allow")[0];
        foreach (var tag in MemberTags.All)
        {
            var label = card.QuerySelector($"[data-testid='rule-tag-{tag}']")!.Closest("label")!.TextContent;
            Assert.Equal(MemberTags.OptIn.Contains(tag), label.Contains("opt-in"));
        }
    }

    [Fact]
    public async Task WhenATagIsChecked_ThenTheRuleSelectsIt()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await component.Find("[data-testid='role-edit-allow-rule-0'] input[data-testid='rule-tag-state']").ChangeAsync(new ChangeEventArgs { Value = true });

        // Assert
        Assert.Equal([MemberTags.State], component.Instance.GetEditedRole().Allow[0].Tags.ToArray());
    }

    [Fact]
    public void WhenALoadedTagIsInAnotherCase_ThenItsCheckboxIsCheckedAndTheRoleIsValid()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Tags = ["STATE"], Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        Assert.Equal([MemberTags.State], GetCheckedTags(GetCards(component, "allow")[0]));
        Assert.True(component.Instance.IsValid);
    }

    [Fact]
    public async Task WhenATagLoadedInAnotherCaseIsUnchecked_ThenEverySpellingOfItIsRemoved()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Tags = ["STATE", "state", "Secret"], Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await component.Find("[data-testid='role-edit-allow-rule-0'] input[data-testid='rule-tag-state']").ChangeAsync(new ChangeEventArgs { Value = false });

        // Assert
        Assert.Equal(["Secret"], component.Instance.GetEditedRole().Allow[0].Tags.ToArray());
    }

    [Fact]
    public void WhenALoadedTagIsUnknown_ThenItIsAnErrorChipAndTheRoleIsInvalid()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Tags = ["operations"], Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var chip = component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-tag-unknown']");
        Assert.Contains("mud-chip-color-error", chip.ClassName);
        Assert.Equal("Unknown tag", Assert.Single(component.FindComponent<RuleCard>().FindComponents<MudTooltip>()).Instance.Text);
        Assert.False(component.Instance.IsValid);
    }

    [Fact]
    public async Task WhenTheChipOfAnUnknownTagIsRemoved_ThenTheTagIsRemovedAndTheRoleIsValid()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Tags = ["operations"], Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await component.Find("[data-testid='role-edit-allow-rule-0'] button[aria-label='Remove operations']").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Empty(component.Instance.GetEditedRole().Allow[0].Tags);
        Assert.True(component.Instance.IsValid);
    }

    [Fact]
    public async Task WhenTheTypeFieldIsSearched_ThenItSuggestsTheKnownTypesAndTheTypedText()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        var typeInput = component.FindComponents<ChipListInput>().Single(input => input.Instance.TestId == "rule-types");
        var search = typeInput.FindComponent<MudAutocomplete<string>>().Instance.SearchFunc!;

        // Act
        var suggestions = await search("o", CancellationToken.None)!;

        // Assert
        Assert.Equal(
            [
                "o",
                typeof(HomeBlaze.Abstractions.IConfigurable).FullName!,
                typeof(HomeBlaze.Abstractions.IIconProvider).FullName!,
                typeof(HomeBlaze.Abstractions.ITitleProvider).FullName!,
                typeof(TestGenericDevice).FullName!,
                typeof(Role).FullName!,
                typeof(TestRoot).FullName!
            ],
            suggestions);
    }

    [Fact]
    public async Task WhenARegisteredTypeCannotBeNamedByARule_ThenItIsNotSuggested()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        var typeInput = component.FindComponents<ChipListInput>().Single(input => input.Instance.TestId == "rule-types");
        var search = typeInput.FindComponent<MudAutocomplete<string>>().Instance.SearchFunc!;

        // Act
        var suggestions = await search("TestGeneric", CancellationToken.None)!;

        // Assert
        Assert.Equal(["TestGeneric", typeof(TestGenericDevice).FullName!], suggestions);
        Assert.DoesNotContain(typeof(ITestGenericAbstraction<int>).FullName!, typeInput.Instance.Suggestions!);
    }

    [Fact]
    public async Task WhenATypeSuggestionIsPicked_ThenItIsAdded()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        var typeInput = component.FindComponents<ChipListInput>().Single(input => input.Instance.TestId == "rule-types");
        var autocomplete = typeInput.FindComponent<MudAutocomplete<string>>();

        // Act
        await component.InvokeAsync(() => autocomplete.Instance.ValueChanged.InvokeAsync(typeof(TestRoot).FullName!));

        // Assert
        Assert.Equal([typeof(TestRoot).FullName!], component.Instance.GetEditedRole().Allow[0].Types.ToArray());
    }

    [Fact]
    public async Task WhenValidTextIsTypedAndTheFieldLosesFocus_ThenItIsAddedAsAChip()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        var selector = "[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths'] input";
        await component.Find(selector).InputAsync(new ChangeEventArgs { Value = " Devices/** " });

        // Act
        await component.Find(selector).BlurAsync(new FocusEventArgs());

        // Assert
        Assert.Equal(["Devices/**"], GetChips(GetCards(component, "allow")[0], "rule-paths"));
        Assert.Equal(["Devices/**"], component.Instance.GetEditedRole().Allow[0].Paths.ToArray());
        Assert.True(component.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenValidTextIsTypedButNotAdded_ThenSavingIncludesIt()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        await TypeTextAsync(component, "role-edit-allow-rule-0", "rule-paths", "Devices/*");
        await TypeTextAsync(component, "role-edit-allow-rule-0", "rule-types", typeof(TestDevice).FullName!);

        // Act
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal(
            [new PermissionRule { Paths = ["Devices/*"], Types = [typeof(TestDevice).FullName!], Actions = [PermissionAction.Read] }],
            Graph.GetRole("kitchen").Allow);
    }

    [Fact]
    public async Task WhenInvalidTextIsTypedButNotAdded_ThenTheRoleIsInvalidUntilItIsCleared()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        var validity = new List<bool>();
        component.Instance.IsValidChanged += validity.Add;

        // Act
        await TypeTextAsync(component, "role-edit-allow-rule-0", "rule-paths", "/Devices");
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None)));

        // Assert
        Assert.False(component.Instance.IsValid);
        Assert.Same(role, Graph.GetRole("kitchen"));
        Assert.Single(component.FindAll("[data-testid='role-edit-tab-allow-error']"));

        // Act
        await TypeTextAsync(component, "role-edit-allow-rule-0", "rule-paths", "");

        // Assert
        Assert.True(component.Instance.IsValid);
        Assert.Equal([false, true], validity);
        Assert.Empty(component.FindAll("[data-testid='role-edit-tab-allow-error']"));
    }

    [Fact]
    public async Task WhenInvalidTextIsTypedIntoADenyRule_ThenOnlyTheDenyTabShowsTheErrorMarkerUntilItIsCleared()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Deny = [new PermissionRule { Actions = [PermissionAction.Write] }];
        var component = RenderEditor(role);

        // Act
        await TypeTextAsync(component, "role-edit-deny-rule-0", "rule-paths", "/Devices");

        // Assert
        Assert.False(component.Instance.IsValid);
        Assert.Single(component.FindAll("[data-testid='role-edit-tab-deny-error']"));
        Assert.Empty(component.FindAll("[data-testid='role-edit-tab-allow-error']"));

        // Act
        await TypeTextAsync(component, "role-edit-deny-rule-0", "rule-paths", "");

        // Assert
        Assert.True(component.Instance.IsValid);
        Assert.Empty(component.FindAll("[data-testid='role-edit-tab-deny-error']"));
    }

    [Fact]
    public void WhenEverySelectorOfARuleIsEmpty_ThenTheCardWarnsThatItAppliesToEveryMember()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow =
        [
            new PermissionRule { Actions = [PermissionAction.Read] },
            new PermissionRule { Tags = [MemberTags.State], Actions = [PermissionAction.Write] }
        ];
        role.Deny = [new PermissionRule { Actions = [PermissionAction.Write] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var allowWarning = GetCards(component, "allow")[0].QuerySelector("[data-testid='rule-any-member-warning']");
        Assert.Equal("This rule applies to every member.", allowWarning?.TextContent.Trim());
        Assert.Contains("mud-alert-text-error", allowWarning!.ClassName);
        Assert.Null(GetCards(component, "allow")[1].QuerySelector("[data-testid='rule-any-member-warning']"));

        var denyWarning = GetCards(component, "deny")[0].QuerySelector("[data-testid='rule-any-member-warning']");
        Assert.Contains("mud-alert-text-warning", denyWarning!.ClassName);
        Assert.All(component.FindComponents<RuleCard>().SelectMany(card => card.FindComponents<MudAlert>()),
            alert => Assert.True(string.IsNullOrEmpty(alert.Instance.Icon)));
        Assert.True(component.Instance.IsValid);
    }

    [Theory]
    [InlineData("**")]
    [InlineData("**/*")]
    [InlineData("**/**")]
    public void WhenTheOnlySelectorOfARuleIsAPathMatchingEveryMember_ThenTheCardWarnsThatItAppliesToEveryMember(string path)
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow =
        [
            new PermissionRule { Paths = [path], Actions = [PermissionAction.Read] },
            new PermissionRule { Paths = [path], Tags = [MemberTags.State], Actions = [PermissionAction.Write] }
        ];

        // Act
        var component = RenderEditor(role);

        // Assert
        Assert.NotNull(GetCards(component, "allow")[0].QuerySelector("[data-testid='rule-any-member-warning']"));
        Assert.Null(GetCards(component, "allow")[1].QuerySelector("[data-testid='rule-any-member-warning']"));
    }

    [Fact]
    public void WhenADenyPathNamesAPropertyHoldingASubject_ThenTheCardHintsThatItMatchesOnlyThatMember()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Deny = [new PermissionRule { Paths = ["Devices/Child", "Devices/Temperature", "Devices/*"], Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var hint = component.Find("[data-testid='role-edit-deny-rule-0'] [data-testid='rule-single-member-hint']");
        Assert.Equal(Graph.Service.GetDenyPathPatternWarning("Devices/Child"), hint.TextContent.Trim());
        Assert.Contains("'Devices/Child/**'", hint.TextContent);
        Assert.Contains("mud-alert-text-warning", hint.ClassName);
    }

    [Fact]
    public void WhenAnAllowPathNamesAPropertyHoldingASubject_ThenTheCardHasNoHint()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Paths = ["Devices/Child"], Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        Assert.Empty(component.FindAll("[data-testid='rule-single-member-hint']"));
    }

    [Fact]
    public async Task WhenATypedPathNamesAnEntry_ThenTheFieldWarnsAndTheAddedChipIsAWarningThatKeepsTheRoleValid()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await TypeTextAsync(component, "role-edit-allow-rule-0", "rule-paths", "Devices");
        var textWarning = component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths-text-warning']").TextContent;
        await EnterTextAsync(component, "role-edit-allow-rule-0", "rule-paths", "Devices");

        // Assert
        Assert.StartsWith("Path pattern 'Devices' names a subject, not a member", textWarning);
        Assert.Empty(component.FindAll("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths-text-warning']"));
        var chip = component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths-chip']");
        Assert.Contains("mud-chip-color-warning", chip.ClassName);
        Assert.True(component.Instance.IsValid);
    }

    [Fact]
    public async Task WhenALoadedSelectorListsAValueTwice_ThenTheLaterOneIsAnErrorChipUntilItIsRemoved()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Paths = ["**/TurnOn", "**/TurnOn"], Types = [typeof(TestRoot).FullName!, typeof(TestRoot).FullName!], Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var chips = component.FindAll("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths-chip']");
        Assert.Equal(2, chips.Count);
        Assert.DoesNotContain("mud-chip-color-error", chips[0].ClassName);
        Assert.Contains("mud-chip-color-error", chips[1].ClassName);
        var typeChips = component.FindAll("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-types-chip']");
        Assert.Contains("mud-chip-color-error", typeChips[1].ClassName);
        Assert.All(component.FindComponent<RuleCard>().FindComponents<MudTooltip>(), tooltip => Assert.Equal("Listed twice.", tooltip.Instance.Text));
        Assert.False(component.Instance.IsValid);

        // Act
        await RemoveChipAsync(component, "role-edit-allow-rule-0", "rule-paths", 1);
        await RemoveChipAsync(component, "role-edit-allow-rule-0", "rule-types", 1);

        // Assert
        Assert.Equal(["**/TurnOn"], component.Instance.GetEditedRole().Allow[0].Paths.ToArray());
        Assert.Equal([typeof(TestRoot).FullName!], component.Instance.GetEditedRole().Allow[0].Types.ToArray());
        Assert.True(component.Instance.IsValid);
    }

    [Fact]
    public async Task WhenAPathWithACommaIsEntered_ThenItIsAddedAsOneChip()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await EnterTextAsync(component, "role-edit-allow-rule-0", "rule-paths", " Devices/Living room, left/** ");

        // Assert
        Assert.Equal(["Devices/Living room, left/**"], GetChips(GetCards(component, "allow")[0], "rule-paths"));
        Assert.True(component.Instance.IsValid);
    }

    [Fact]
    public async Task WhenALoadedPathHasAComma_ThenItIsValidAndSaved()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        var rule = new PermissionRule { Paths = ["Devices/Living room, left/**"], Actions = [PermissionAction.Read] };
        role.Allow = [rule];
        var component = RenderEditor(role);

        // Act: saving throws for an invalid role.
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        var chip = component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-paths-chip']");
        Assert.DoesNotContain("mud-chip-color-error", chip.ClassName);
        Assert.NotSame(role, Graph.GetRole("kitchen"));
        Assert.Equal([rule], Graph.GetRole("kitchen").Allow);
    }

    [Theory]
    [InlineData("I Light")]
    [InlineData("ILight,ISwitch")]
    public async Task WhenATypeNameWithWhitespaceOrACommaIsEntered_ThenItIsRejected(string text)
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await EnterTextAsync(component, "role-edit-allow-rule-0", "rule-types", text);

        // Assert
        Assert.Contains("A type name contains no whitespace or comma; add each type on its own.",
            component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-types']").TextContent);
        Assert.Empty(GetChips(GetCards(component, "allow")[0], "rule-types"));
        Assert.False(component.Instance.IsValid);
    }

    [Theory]
    [InlineData("ILight")]
    [InlineData("HomeBlaze.*")]
    public async Task WhenATypeNameThatCannotCompileIsEntered_ThenItIsRejectedWithTheCompileErrorAndSavingIsBlocked(string text)
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await EnterTextAsync(component, "role-edit-allow-rule-0", "rule-types", text);

        // Assert
        Assert.Contains($"A rule has the type '{text}', which is not a full type name;",
            component.Find("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-types']").TextContent);
        Assert.Empty(GetChips(GetCards(component, "allow")[0], "rule-types"));
        Assert.False(component.Instance.IsValid);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None)));
        Assert.Same(role, Graph.GetRole("kitchen"));
    }

    [Theory]
    [InlineData("MyPlugin.Devices.ILight")]
    [InlineData("MyPlugin.Devices.Outer+Nested")]
    public async Task WhenAFullTypeNameIsEntered_ThenItIsAddedAndSaved(string text)
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await EnterTextAsync(component, "role-edit-allow-rule-0", "rule-types", text);
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal([text], GetChips(GetCards(component, "allow")[0], "rule-types"));
        Assert.Equal([text], Graph.GetRole("kitchen").Allow[0].Types.ToArray());
    }

    [Theory]
    [InlineData("Types", "ILight", "A rule has the type 'ILight', which is not a full type name; use the namespace and name of a type that is not generic, such as 'MyApp.Devices.ILight', without assembly or wildcards, or select by path or tag.")]
    [InlineData("Types", "HomeBlaze.*", "A rule has the type 'HomeBlaze.*', which is not a full type name; use the namespace and name of a type that is not generic, such as 'MyApp.Devices.ILight', without assembly or wildcards, or select by path or tag.")]
    [InlineData("Types", "System.Collections.Generic.List`1", "A rule has the type 'System.Collections.Generic.List`1', which is not a full type name; use the namespace and name of a type that is not generic, such as 'MyApp.Devices.ILight', without assembly or wildcards, or select by path or tag.")]
    [InlineData("Types", "ILight,ISwitch", "A type name contains no whitespace or comma; add each type on its own.")]
    [InlineData("Types", "I Light", "A type name contains no whitespace or comma; add each type on its own.")]
    [InlineData("Paths", "Devices ", "Has leading or trailing whitespace.")]
    public void WhenALoadedValueWouldBeRejected_ThenItIsAnErrorChipAndTheRoleIsInvalid(string selector, string value, string expectedError)
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        var rule = new PermissionRule { Actions = [PermissionAction.Read] };
        role.Allow = [selector switch
        {
            "Types" => rule with { Types = [value] },
            _ => rule with { Paths = [value] }
        }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var chip = component.Find($"[data-testid='role-edit-allow-rule-0'] [data-testid='rule-{selector.ToLowerInvariant()}-chip']");
        Assert.Contains("mud-chip-color-error", chip.ClassName);
        var tooltip = Assert.Single(component.FindComponent<RuleCard>().FindComponents<MudTooltip>());
        Assert.Equal(expectedError, tooltip.Instance.Text);
        Assert.False(component.Instance.IsValid);
    }

    [Fact]
    public void WhenATypeIsNotKnown_ThenItsChipWarnsWithoutMakingTheRoleInvalid()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Types = [typeof(TestRoot).FullName!, typeof(Role).FullName!, typeof(TestRoot).FullName!.ToLowerInvariant()], Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var chips = component.FindAll("[data-testid='role-edit-allow-rule-0'] [data-testid='rule-types-chip']");
        Assert.DoesNotContain("mud-chip-color-warning", chips[0].ClassName);
        Assert.DoesNotContain("mud-chip-color-warning", chips[1].ClassName);
        Assert.Contains("mud-chip-color-warning", chips[2].ClassName);
        var tooltip = Assert.Single(component.FindComponent<RuleCard>().FindComponents<MudTooltip>());
        Assert.Equal("No known subject type or interface has this name; check its spelling and case.", tooltip.Instance.Text);
        Assert.True(component.Instance.IsValid);
    }

    [Fact]
    public void WhenARuleCardIsShown_ThenItHasAFieldPerSelectorAndTheTypesSayTheyAreCaseSensitive()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var inputs = component.FindComponents<ChipListInput>();
        Assert.Equal(["rule-paths", "rule-types"], inputs.Select(input => input.Instance.TestId));
        var typesHelperText = inputs.Single(input => input.Instance.TestId == "rule-types").Instance.HelperText;
        Assert.Contains("by full name", typesHelperText);
        Assert.Contains("case-sensitive", typesHelperText);
    }

    [Fact]
    public void WhenARuleCardIsShown_ThenThePathsFieldGivesMemberPathExamplesAndEachTabSaysOnceHowToAdd()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var inputs = component.FindComponents<ChipListInput>();
        var paths = inputs.Single(input => input.Instance.TestId == "rule-paths").Instance;
        Assert.Equal("Devices/Sonos/*", paths.Placeholder);
        Assert.Contains("without a leading /, as in Devices/**/Volume", paths.HelperText);
        Assert.Contains("**/TurnOn a member by name anywhere", paths.HelperText);
        Assert.All(inputs, input => Assert.DoesNotContain("click Add", input.Instance.HelperText));
        Assert.All(component.FindAll("[data-testid='role-edit-field-hint']"), hint => Assert.Equal(
            "In each field, press Enter, click Add or leave the field to add the typed text.",
            hint.TextContent.Trim()));
        Assert.Equal(2, component.FindAll("[data-testid='role-edit-field-hint']").Count);
    }

    [Fact]
    public void WhenRulesAreShown_ThenEachRemoveButtonNamesItsRule()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }, new PermissionRule { Actions = [PermissionAction.Write] }];
        role.Deny = [new PermissionRule { Actions = [PermissionAction.Write] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        Assert.Equal(
            ["Remove allow rule 1", "Remove allow rule 2", "Remove deny rule 1"],
            component.FindAll("[data-testid='rule-remove']").Select(button => button.GetAttribute("aria-label")));
    }

    [Fact]
    public async Task WhenALoadedRuleHasAnUnknownAction_ThenItIsAnErrorChipAndTheRoleIsInvalidUntilItIsRemoved()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read, new PermissionAction("run")] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var card = component.FindComponent<RuleCard>();
        var chip = Assert.Single(card.FindComponents<MudChip<string>>());
        Assert.Equal("run", chip.Find(".mud-chip-content").TextContent.Trim());
        Assert.Contains("mud-chip-color-error", chip.Find(".mud-chip").ClassName);
        Assert.Equal("Unknown action", Assert.Single(card.FindComponents<MudTooltip>()).Instance.Text);
        Assert.False(component.Instance.IsValid);

        // Act
        await chip.Find(".mud-chip-close-button").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal([PermissionAction.Read], component.Instance.GetEditedRole().Allow[0].Actions.ToArray());
        Assert.True(component.Instance.IsValid);
    }
}
