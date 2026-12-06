using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests.Infrastructure;

/// <summary>Opens the editor of a stored automation.</summary>
internal static class AutomationEditorExtensions
{
    private const int Timeout = 30000;

    /// <summary>
    /// Opens the page of the automation <paramref name="name"/>, or uses the open <paramref name="page"/>, opens its edit
    /// dialog with its Edit button, and then the tab with the name <paramref name="tab"/>, when one is given.
    /// </summary>
    public static async Task<(IPage Page, ILocator Dialog)> OpenAutomationEditorAsync(this PlaywrightFixture fixture, string name, IPage? page = null, string? tab = null)
    {
        page ??= await fixture.OpenSubjectPageAsync(name);
        await page.GetByTestId("automation-edit").ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(dialog.GetByTestId("automation-editor")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await dialog.WaitForDialogFocusAsync();
        if (tab is not null)
        {
            await dialog.GetByRole(AriaRole.Tab, new() { Name = tab }).ClickAsync();
        }

        return (page, dialog);
    }
}
