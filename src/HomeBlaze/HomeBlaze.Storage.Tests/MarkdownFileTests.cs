using System.Text;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Samples;
using HomeBlaze.Services;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Messaging;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Storage.Tests;

public class MarkdownFileTests
{
    [Fact]
    public void FrontmatterParser_WithNavigationTitle_ReturnsNavigationTitle()
    {
        var content = """
            ---
            navTitle: My Nav Title
            title: Regular Title
            ---
            # Content
            """;

        var result = FrontmatterParser.Parse<MarkdownFrontmatter>(content);

        Assert.NotNull(result);
        Assert.Equal("My Nav Title", result.NavTitle);
    }

    [Fact]
    public void FrontmatterParser_WithNavTitle_ReturnsNavTitle()
    {
        var content = """
            ---
            nav_title: My Nav Title
            title: Regular Title
            ---
            # Content
            """;

        var result = FrontmatterParser.Parse<MarkdownFrontmatter>(content);

        Assert.NotNull(result);
        Assert.Equal("My Nav Title", result.NavTitle);
    }

    [Fact]
    public void FrontmatterParser_WithOnlyTitle_ReturnsTitle()
    {
        var content = """
            ---
            title: Regular Title
            ---
            # Content
            """;

        var result = FrontmatterParser.Parse<MarkdownFrontmatter>(content);

        Assert.NotNull(result);
        Assert.Equal("Regular Title", result.Title);
    }

    [Fact]
    public void FrontmatterParser_WithQuotedTitle_RemovesQuotes()
    {
        var content = """
            ---
            title: "Quoted Title"
            ---
            # Content
            """;

        var result = FrontmatterParser.Parse<MarkdownFrontmatter>(content);

        Assert.NotNull(result);
        Assert.Equal("Quoted Title", result.Title);
    }

    [Fact]
    public void WhenFrontmatterHasPosition_ThenTheRestIsStillRead()
    {
        // Arrange
        var content = """
            ---
            title: Test
            position: 5
            ---
            # Content
            """;

        // Act
        var result = FrontmatterParser.Parse<MarkdownFrontmatter>(content);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Test", result.Title);
    }

    [Fact]
    public void FrontmatterParser_WithIcon_ReturnsIcon()
    {
        var content = """
            ---
            title: Test
            icon: mdi-home
            ---
            # Content
            """;

        var result = FrontmatterParser.Parse<MarkdownFrontmatter>(content);

        Assert.NotNull(result);
        Assert.Equal("mdi-home", result.Icon);
    }

    [Fact]
    public void FrontmatterParser_WithoutFrontMatter_ReturnsNull()
    {
        var content = "# Just Content\nNo front matter here";

        var result = FrontmatterParser.Parse<MarkdownFrontmatter>(content);

        Assert.Null(result);
    }

    [Fact]
    public void FrontmatterParser_WithEmptyFrontMatter_ReturnsNull()
    {
        var content = """
            ---
            ---
            # Content
            """;

        var result = FrontmatterParser.Parse<MarkdownFrontmatter>(content);

        Assert.Null(result);
    }

    [Fact]
    public void FrontmatterParser_WithEmptyContent_ReturnsNull()
    {
        var result = FrontmatterParser.Parse<MarkdownFrontmatter>("");

        Assert.Null(result);
    }

    [Fact]
    public async Task MarkdownFile_Title_WithFrontmatter_ReturnsFrontmatterTitle()
    {
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        var content = """
            ---
            title: Frontmatter Title
            ---
            # Content
            """;
        await WriteFileAsync(storage, "test.md", content);

        var markdown = CreateMarkdownFile(serviceProvider, storage, "test.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        Assert.Equal("Frontmatter Title", markdown.Title);
    }

    [Fact]
    public async Task MarkdownFile_Title_WithoutFrontmatter_ReturnsFormattedFilename()
    {
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "my-test-document.md", "# Content");

        var markdown = CreateMarkdownFile(serviceProvider, storage, "my-test-document.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        Assert.Equal("My Test Document", markdown.Title);
    }

    [Fact]
    public async Task MarkdownFile_NavigationTitle_WithFrontmatter_ReturnsNavTitle()
    {
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        var content = """
            ---
            title: Regular Title
            navTitle: Nav Title
            ---
            # Content
            """;
        await WriteFileAsync(storage, "test.md", content);

        var markdown = CreateMarkdownFile(serviceProvider, storage, "test.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        Assert.Equal("Nav Title", markdown.NavigationTitle);
    }

    [Fact]
    public async Task MarkdownFile_Icon_WithFrontmatter_ReturnsCustomIcon()
    {
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        var content = """
            ---
            title: Test
            icon: mdi-custom
            ---
            # Content
            """;
        await WriteFileAsync(storage, "test.md", content);

        var markdown = CreateMarkdownFile(serviceProvider, storage, "test.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        Assert.Equal("mdi-custom", markdown.NavigationIconName);
    }

    [Theory]
    [InlineData(null, NavigationLocation.NavBar, AppBarAlignment.Left)]
    [InlineData("", NavigationLocation.NavBar, AppBarAlignment.Left)]
    [InlineData("location: AppBar\n", NavigationLocation.AppBar, AppBarAlignment.Left)]
    [InlineData("location: AppBar\nalignment: Left\n", NavigationLocation.AppBar, AppBarAlignment.Left)]
    [InlineData("location: AppBar\nalignment: Right\n", NavigationLocation.AppBar, AppBarAlignment.Right)]
    [InlineData("location: AppBar\nalignment: Menu\n", NavigationLocation.AppBar, AppBarAlignment.Menu)]
    public async Task WhenFrontmatterSetsTheLocationAndAlignment_ThenThePageHasThem(
        string? frontmatter, NavigationLocation expectedLocation, AppBarAlignment expectedAlignment)
    {
        // Arrange
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        // Null stands for a file without any front matter.
        var content = frontmatter is null ? "# Content\n" : $"---\ntitle: Test\n{frontmatter}---\n# Content\n";
        await WriteFileAsync(storage, "test.md", content);
        var markdown = CreateMarkdownFile(serviceProvider, storage, "test.md");

        // Act
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Assert
        Assert.Equal(expectedLocation, markdown.PageLocation);
        Assert.Equal(expectedAlignment, markdown.AppBarAlignment);
    }

    [Fact]
    public async Task MarkdownFile_Icon_WithoutFrontmatter_ReturnsDefaultIcon()
    {
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "test.md", "# Content");

        var markdown = CreateMarkdownFile(serviceProvider, storage, "test.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        Assert.Equal("Article", markdown.IconName);
    }

    [Fact]
    public async Task MarkdownFile_Refresh_UpdatesFrontmatter()
    {
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        var content1 = """
            ---
            title: First Title
            ---
            # Content
            """;
        await WriteFileAsync(storage, "test.md", content1);

        var markdown = CreateMarkdownFile(serviceProvider, storage, "test.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);
        Assert.Equal("First Title", markdown.Title);

        var content2 = """
            ---
            title: Second Title
            ---
            # Content
            """;
        await WriteFileAsync(storage, "test.md", content2);
        await markdown.OnFileChangedAsync(CancellationToken.None);

        Assert.Equal("Second Title", markdown.Title);
    }

    [Fact]
    public async Task MarkdownFile_ReadEvaluatedContent_WithUnresolvableExpression_ReturnsEmptyForExpression()
    {
        // Arrange
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "test.md", "Missing: {{ does/not/exist }}");
        var markdown = CreateMarkdownFile(serviceProvider, storage, "test.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Act
        var result = markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("Missing: ", result);
    }

    [Fact]
    public async Task MarkdownFile_ReadEvaluatedContent_WithoutExpressions_ReturnsContentUnchanged()
    {
        // Arrange
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "test.md", "# Heading\n\nPlain body, no expressions.");
        var markdown = CreateMarkdownFile(serviceProvider, storage, "test.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Act
        var result = markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("# Heading\n\nPlain body, no expressions.", result);
    }

    [Fact]
    public async Task MarkdownFile_ReadEvaluatedContent_WithEmptyContent_ReturnsEmpty()
    {
        // Arrange
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "test.md", string.Empty);
        var markdown = CreateMarkdownFile(serviceProvider, storage, "test.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Act
        var result = markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(string.Empty, result);
    }

    [Theory]
    [InlineData(true, "Relative: 750 (/Devices/motor/CurrentSpeed), absolute: 750 (/Devices/motor/CurrentSpeed), missing: ")]
    [InlineData(false, "Relative: 750, absolute: 750, missing: ")]
    [InlineData(null, "Relative: 750, absolute: 750, missing: ")]
    public async Task WhenReadingEvaluatedContent_ThenSourcePathsFollowTheResolvedValuesOnlyWhenRequested(bool? includeSourcePaths, string expected)
    {
        // Arrange
        var markdown = await CreatePageInGraphAsync(
            "Relative: {{ ../../Devices/motor/CurrentSpeed }}, absolute: {{ /Devices/motor/CurrentSpeed }}, missing: {{ does/not/exist }}");

        // Act
        var result = includeSourcePaths is { } include ? markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted, include) : markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task WhenAPageIsInTheGraph_ThenReadEvaluatedContentTakesAnOptionalSourcePathsParameter()
    {
        // Arrange
        var markdown = await CreatePageInGraphAsync("Text");

        // Act
        var method = (MethodMetadata)markdown.TryGetRegisteredSubject()!.TryGetProperty("ReadEvaluatedContent")!.GetValue()!;

        // Assert
        Assert.Equal(MethodKind.Query, method.Kind);
        var parameter = Assert.Single(method.Parameters, parameter => parameter.RequiresInput);
        Assert.Equal("includeSourcePaths", parameter.Name);
        Assert.True(parameter.IsNullable);
        Assert.Contains(method.Parameters, service => service.IsFromServices && service.Type == typeof(IUserPermissions));
        using var services = new ServiceCollection().AddSingleton<IUserPermissions>(FixedPermissions.DenyAll).BuildServiceProvider();
        Assert.Equal("Text", await method.InvokeAsync([null], services, CancellationToken.None));
    }

    [Theory]
    [InlineData("ReplaceContent", new object[] { "# Rewritten" })]
    [InlineData("ReplaceText", new object[] { "Text", "Rewritten" })]
    public async Task WhenAPageOperationRunsWithTheServicesOfACallerWhoMayNotRunIt_ThenItIsRefused(string methodName, object[] parameters)
    {
        // Arrange: as the browser and automations run an operation, with the permissions of the caller as a service
        var markdown = await CreatePageInGraphAsync("Text");
        var member = markdown.TryGetRegisteredSubject()!.TryGetProperty(methodName)!;
        var method = (MethodMetadata)member.GetValue()!;
        using var services = new ServiceCollection().AddSingleton<IUserPermissions>(new TestUserPermissions { CannotInvoke = { member } }).BuildServiceProvider();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => method.InvokeAsync(parameters, services, CancellationToken.None));
        Assert.Equal("This page is not editable. The access policy does not allow it.", exception.Message);
        Assert.Equal("Text", await ReadStoredPageAsync(markdown));
    }

    [Theory]
    [InlineData(false, "Secret: , public: visible")]
    [InlineData(true, "Secret: , public: visible (/Devices/motor/Host)")]
    public async Task WhenAPageReadsASecretConfigurationProperty_ThenItIsNotRendered(bool includeSourcePaths, string expected)
    {
        // Arrange
        var markdown = await CreatePageInGraphAsync(
            "Secret: {{ /Devices/motor/Password }}, public: {{ ../../Devices/motor/Host }}",
            new EmbeddedSecretDevice { Password = "s3cr3t", Host = "visible" });

        // Act
        var result = markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted, includeSourcePaths);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task WhenThePageViewShowsASecretConfigurationProperty_ThenItsExpressionHasNoValue()
    {
        // Arrange
        var markdown = await CreatePageInGraphAsync(
            "Secret: {{ /Devices/motor/Password }}, public: {{ /Devices/motor/Host }}",
            new EmbeddedSecretDevice { Password = "s3cr3t", Host = "visible" });

        // Act
        var expressions = markdown.Children.Values.OfType<RenderExpression>().ToDictionary(expression => expression.Text);

        // Assert
        Assert.Equal(string.Empty, expressions["/Devices/motor/Password"].GetText(timeZone: null, FixedPermissions.Unrestricted));
        Assert.Equal("visible", expressions["/Devices/motor/Host"].GetText(timeZone: null, FixedPermissions.Unrestricted));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task WhenReadingTheRawContent_ThenSecretValuesInTheBlocksAreHidden(string lineEnding)
    {
        // Arrange: secrets as arguments and in json blocks, of a widget block, of a widget inside a card and of a
        // typed slot block, next to blocks without secrets and blocks whose type is unknown.
        var device = typeof(EmbeddedSecretDevice).FullName;
        var content = $$$"""
            # Gateway

            :: {{{device}}}#gateway Host=192.168.1.10 Password=s3cr3t
            ::

            :: {{{device}}}#jsongateway
            ```json
            {
              "Host": "10.0.0.2",
              "Password": "json-secret"
            }
            ```
            ::

            :: {{{typeof(Motor).FullName}}}#plain Name=Plain TargetSpeed=1000
            ::

            :: HomeBlaze.Components.Card#card Title="Card Title"
            ::: {{{device}}}#cardgateway Host=card-host Password="card secret"
            :::
            ::

            :: {{{typeof(SecretSlotHost).FullName}}}#host
            ::: Gateway Host=slot-host Password=slot-secret
            :::
            ::

            :: Unknown.Device#unknown Token="also secret"
            ```json
            { "Key": "json also secret" }
            ```
            ::

            Gateway at {{ gateway/Host }}, password {{ gateway/Password }}.
            """.ReplaceLineEndings(lineEnding);
        var markdown = await CreatePageInGraphAsync(content);

        // Act
        var raw = markdown.ReadRawContent();
        var evaluated = markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.IsType<EmbeddedSecretDevice>(markdown.Children["gateway"]);
        Assert.IsType<EmbeddedSecretDevice>(markdown.Children["jsongateway"]);
        var cardContent = Assert.IsType<MarkdownFragment>(Assert.IsType<HomeBlaze.Components.Card>(markdown.Children["card"]).Content);
        Assert.Single(cardContent.Children.Values.OfType<EmbeddedSecretDevice>());
        Assert.Single(Assert.IsType<SecretSlotHost>(markdown.Children["host"]).Gateways);
        foreach (var result in new[] { raw, evaluated })
        {
            Assert.NotNull(result);
            Assert.DoesNotContain("s3cr3t", result);
            Assert.DoesNotContain("json-secret", result);
            Assert.DoesNotContain("card secret", result);
            Assert.DoesNotContain("slot-secret", result);
            Assert.DoesNotContain("also secret", result);
            Assert.Contains($":: {device}#gateway Host=192.168.1.10 Password=***{lineEnding}", result);
            Assert.Contains($"\"Host\": \"10.0.0.2\",{lineEnding}  \"Password\": \"***\"", result);
            Assert.Contains($"::: {device}#cardgateway Host=card-host Password=***{lineEnding}", result);
            Assert.Contains("::: Gateway Host=slot-host Password=***" + lineEnding, result);
            Assert.Contains($":: Unknown.Device#unknown Token=***{lineEnding}```json{lineEnding}***{lineEnding}```{lineEnding}", result);
            Assert.Contains($":: {typeof(Motor).FullName}#plain Name=Plain TargetSpeed=1000{lineEnding}", result);
            Assert.Contains(":: HomeBlaze.Components.Card#card Title=\"Card Title\"" + lineEnding, result);
        }

        Assert.EndsWith("Gateway at {{ gateway/Host }}, password {{ gateway/Password }}.", raw);
        Assert.EndsWith("Gateway at 192.168.1.10, password .", evaluated);
        Assert.Equal(content, markdown.Content);
    }

    private static readonly string PageWithSecretBlock =
        $":: {typeof(EmbeddedSecretDevice).FullName}#gateway Host=gateway-host Password=s3cr3t\n::\n\nThe gateway is at {{{{ gateway/Host }}}}.";

    [Theory]
    [InlineData("Password=s")]
    [InlineData("Password=s3cr3t")]
    [InlineData("s3cr3t")]
    [InlineData("Password=***")]
    public async Task WhenAPassageProbesASecretValue_ThenItIsNotFoundLikeAWrongGuess(string probe)
    {
        // Arrange
        var markdown = await CreatePageInGraphAsync(PageWithSecretBlock);
        var wrongGuess = probe.Replace("s3cr3t", "x9y8z7").Replace("Password=s", "Password=x").Replace("***", "xyz");

        // Act
        var probeException = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync(probe, probe, FixedPermissions.Unrestricted, CancellationToken.None));
        var wrongGuessException = await Assert.ThrowsAsync<ArgumentException>(
            () => markdown.ReplaceTextAsync(wrongGuess, wrongGuess, FixedPermissions.Unrestricted, CancellationToken.None));

        // Assert
        Assert.Equal(wrongGuessException.Message, probeException.Message);
        Assert.StartsWith("The text to replace was not found in page.md.", probeException.Message);
        Assert.Equal(PageWithSecretBlock, await ReadStoredPageAsync(markdown));
    }

    [Theory]
    [InlineData("s3cr3t")]
    [InlineData("wrong-guess")]
    public async Task WhenTheContentRepeatsABlockWithARealOrAGuessedSecretValue_ThenBothAreRejectedAlike(string password)
    {
        // Arrange
        var markdown = await CreatePageInGraphAsync(PageWithSecretBlock);
        var content = PageWithSecretBlock.Replace("Password=s3cr3t", "Password=" + password) + "\n\nAdded text.";

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => markdown.ReplaceContentAsync(content, FixedPermissions.Unrestricted, CancellationToken.None));
        Assert.StartsWith("Only layout blocks can be added", exception.Message);
        Assert.Equal(PageWithSecretBlock, await ReadStoredPageAsync(markdown));
    }

    [Fact]
    public async Task WhenTheContentRepeatsTheBlocksAsReadRawContentShowsThem_ThenTheSecretValuesAreKept()
    {
        // Arrange
        var markdown = await CreatePageInGraphAsync(PageWithSecretBlock);
        var content = markdown.ReadRawContent()!.Replace("The gateway", "The main gateway") + "\n\nAdded text.";

        // Act
        await markdown.ReplaceContentAsync(content, FixedPermissions.Unrestricted, CancellationToken.None);
        await markdown.ReplaceTextAsync("Added text.", "Added and changed text.", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.Contains("Password=***", content);
        Assert.Equal(
            PageWithSecretBlock.Replace("The gateway", "The main gateway") + "\n\nAdded and changed text.",
            await ReadStoredPageAsync(markdown));
    }

    [Fact]
    public async Task WhenAPageIsEdited_ThenLayoutAroundABlockWithASecretKeepsTheSecretAndTheBlock()
    {
        // Arrange
        var markdown = await CreatePageInGraphAsync(PageWithSecretBlock);
        var view = markdown.ReadRawContent()!;

        // Act
        await markdown.ReplaceContentAsync(
            "# Gateway\n\n:: HomeBlaze.Components.Card Title=Note\nA layout card.\n::\n\n" + view, FixedPermissions.Unrestricted, CancellationToken.None);
        await markdown.OnFileChangedAsync(CancellationToken.None);
        var wrapped = await Record.ExceptionAsync(() => markdown.ReplaceContentAsync(
            ":: HomeBlaze.Components.Card Title=Around\n" + view.Replace("::\n", "::::\n").Replace(":: ", ":::: ") + "\n::",
            FixedPermissions.Unrestricted, CancellationToken.None));
        var guessed = await Record.ExceptionAsync(() => markdown.ReplaceContentAsync(
            "# Gateway\n\n" + PageWithSecretBlock, FixedPermissions.Unrestricted, CancellationToken.None));

        // Assert
        Assert.Contains("Password=***", view);
        Assert.Equal(
            "# Gateway\n\n:: HomeBlaze.Components.Card Title=Note\nA layout card.\n::\n\n" + PageWithSecretBlock,
            await ReadStoredPageAsync(markdown));
        Assert.IsType<ArgumentException>(wrapped);
        Assert.IsType<ArgumentException>(guessed);
    }

    [Theory]
    [InlineData("/Devices/motor/Password")]
    [InlineData("/Devices/motor/PlainNote")]
    [InlineData("/Docs/page.md/Content")]
    public async Task WhenAFormattedExpressionOrAValueWidgetReadsAPropertyThatIsNotDisplayable_ThenItShowsNothing(string path)
    {
        // Arrange
        var content =
            $"Raw: {{{{ {path} | raw }}}}, display: {{{{ {path} | display }}}}, public: {{{{ /Devices/motor/Host | raw }}}}.\n\n" +
            $":: HomeBlaze.Components.ValueTile#tile Path=\"../..{path}\"\n::\n\n" +
            $":: HomeBlaze.Components.Indicator#indicator Path=\"../..{path}\"\n::\n";
        var markdown = await CreatePageInGraphAsync(content, new EmbeddedSecretDevice { Password = "s3cr3t", Host = "visible" });
        var resolver = new SubjectPathResolver(((IInterceptorSubject)markdown).Context, () => null);
        var scope = (IPathScope)markdown;

        // Act
        var evaluated = markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted);
        var withSourcePaths = markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted, includeSourcePaths: true);
        var expressions = markdown.Children.Values.OfType<RenderExpression>().ToList();
        var tile = Assert.IsType<HomeBlaze.Components.ValueTile>(scope.TryGetNamedSubject("tile"));
        var indicator = Assert.IsType<HomeBlaze.Components.Indicator>(scope.TryGetNamedSubject("indicator"));
        var hostReading = HomeBlaze.Components.ValueReader.Read(resolver, tile, "../../Devices/motor/Host", null, null, FixedPermissions.Unrestricted);

        // Assert
        Assert.StartsWith("Raw: , display: , public: visible.", evaluated);
        Assert.StartsWith("Raw: , display: , public: visible (/Devices/motor/Host).", withSourcePaths);
        Assert.All(expressions.Where(expression => expression.Text == path), expression =>
            Assert.Equal(string.Empty, expression.GetText(timeZone: null, FixedPermissions.Unrestricted)));
        Assert.True(HomeBlaze.Components.ValueReader.Read(resolver, tile, tile.Path, null, null, FixedPermissions.Unrestricted).IsMissing);
        Assert.Null(HomeBlaze.Components.ValueReader.ReadValue(resolver, indicator, indicator.Path, FixedPermissions.Unrestricted));
        Assert.Equal("visible", hostReading.Value);
        Assert.DoesNotContain("s3cr3t", evaluated);
    }

    [Fact]
    public async Task WhenAnExpressionReadsTheRawSourceOfAPage_ThenItHasNoValue()
    {
        // Arrange: the source holds a secret value, which the content property has as written.
        var content =
            $":: {typeof(EmbeddedSecretDevice).FullName}#gateway Password=s3cr3t\n::\n\n" +
            "Own: {{ Content }}, relative: {{ ../page.md/Content }}, absolute: {{ /Docs/page.md/Content }}, title: {{ Title }}.";
        var markdown = await CreatePageInGraphAsync(content);

        // Act
        var evaluated = markdown.ReadEvaluatedContent(FixedPermissions.Unrestricted);
        var expressions = markdown.Children.Values.OfType<RenderExpression>().ToDictionary(expression => expression.Text);

        // Assert
        Assert.EndsWith("Own: , relative: , absolute: , title: Page.", evaluated);
        Assert.DoesNotContain("s3cr3t", evaluated);
        Assert.Equal(string.Empty, expressions["Content"].GetText(timeZone: null, FixedPermissions.Unrestricted));
        Assert.Equal(string.Empty, expressions["../page.md/Content"].GetText(timeZone: null, FixedPermissions.Unrestricted));
        Assert.Equal(string.Empty, expressions["/Docs/page.md/Content"].GetText(timeZone: null, FixedPermissions.Unrestricted));
        Assert.Equal("Page", expressions["Title"].GetText(timeZone: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public async Task WhenTheContentIsAtTheLimitAndTheHiddenValuesMakeTheFileLarger_ThenItIsWrittenWithThem()
    {
        // Arrange: the limit applies to the content as the caller writes it, so it tells nothing about the hidden values.
        var page = $":: {typeof(EmbeddedSecretDevice).FullName}#gateway Password={new string('s', 1000)}\n::\n\nText.";
        var markdown = await CreatePageInGraphAsync(page);
        var view = markdown.ReadRawContent()!;
        var content = view + new string('a', MarkdownFile.MaxContentSize - Encoding.UTF8.GetByteCount(view));

        // Act
        await markdown.ReplaceContentAsync(content, FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        var stored = await ReadStoredPageAsync(markdown);
        Assert.Equal(page + new string('a', MarkdownFile.MaxContentSize - Encoding.UTF8.GetByteCount(view)), stored);
        Assert.True(Encoding.UTF8.GetByteCount(stored) > MarkdownFile.MaxContentSize);
    }

    [Fact]
    public async Task WhenThePageEndsItsLinesWithCarriageReturnsAlone_ThenItIsRedactedAndAnEditKeepsTheSecret()
    {
        // Arrange
        var page = $"# Gateway\r\r:: {typeof(EmbeddedSecretDevice).FullName}#gateway Host=h Password=s3cr3t\r::\r\rText.";
        var markdown = await CreatePageInGraphAsync(page);

        // Act
        var view = markdown.ReadRawContent();
        await markdown.ReplaceTextAsync("Text.", "Changed text.", FixedPermissions.Unrestricted, CancellationToken.None);

        // Assert
        Assert.DoesNotContain("s3cr3t", view);
        Assert.Equal(page.Replace("Text.", "Changed text."), await ReadStoredPageAsync(markdown));
    }

    [Fact]
    public async Task WhenABlockShowsASecretConfigurationPropertyInItsContent_ThenItsExpressionHasNoValue()
    {
        // Arrange
        var markdown = await CreatePageInGraphAsync(
            """
            :: HomeBlaze.Components.Card#card Title=Device
            Secret: {{ /Devices/motor/Password }}, public: {{ /Devices/motor/Host }}
            ::
            """,
            new EmbeddedSecretDevice { Password = "s3cr3t", Host = "visible" });
        var card = Assert.IsType<HomeBlaze.Components.Card>(markdown.Children["card"]);

        // Act
        var expressions = Assert.IsType<MarkdownFragment>(card.Content).Children.Values
            .OfType<RenderExpression>()
            .ToDictionary(expression => expression.Text);

        // Assert
        Assert.Equal(string.Empty, expressions["/Devices/motor/Password"].GetText(timeZone: null, FixedPermissions.Unrestricted));
        Assert.Equal("visible", expressions["/Devices/motor/Host"].GetText(timeZone: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public async Task WhenAWidgetBetweenParagraphsFails_ThenItsErrorBoxIsBetweenTwoBlockStarts()
    {
        // Arrange
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "blocks.md", "First.\n\n:: Demo.Unknown\n::\n\nAfter.");
        var markdown = CreateMarkdownFile(serviceProvider, storage, "blocks.md");

        // Act
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Assert
        Assert.Collection(markdown.Children.Values.OfType<HtmlSegment>(),
            first => Assert.True(first.EndsWithBlock),
            error => Assert.Contains("markdown-block-error", error.Html),
            after => Assert.True(after.StartsWithBlock));
        var markup = MarkdownMarkup.GetRenderSegments(markdown.Children.Values, timeZone: null, FixedPermissions.Unrestricted).Select(segment => segment.Html).ToArray();
        Assert.Equal(3, markup.Length);
        Assert.Contains("markdown-block-error", markup[1]);
    }

    [Fact]
    public async Task WhenAPageHasTwoParagraphs_ThenEachIsAnHtmlSegmentThatIsABlock()
    {
        // Arrange
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "blocks.md", "First.\n\nSecond.");
        var markdown = CreateMarkdownFile(serviceProvider, storage, "blocks.md");

        // Act
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Assert
        Assert.Collection(
            markdown.Children,
            first => AssertBlock(first, "^Html_0_[0-9a-f]{16}$", "<p>First.</p>\n"),
            second => AssertBlock(second, "^Html_1_[0-9a-f]{16}$", "<p>Second.</p>\n"));

        static void AssertBlock(KeyValuePair<string, IInterceptorSubject> child, string keyPattern, string html)
        {
            var segment = Assert.IsType<HtmlSegment>(child.Value);
            Assert.Equal([html], segment.Blocks.ToArray());
            Assert.True(segment.StartsWithBlock);
            Assert.True(segment.EndsWithBlock);
            Assert.Matches(keyPattern, child.Key);
        }
    }

    [Fact]
    public async Task WhenOnlyTheBlockStartsOfTheHtmlChange_ThenTheHtmlSegmentIsReplaced()
    {
        // Arrange
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "blocks.md", "First.\n\nSecond.");
        var markdown = CreateMarkdownFile(serviceProvider, storage, "blocks.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);
        var before = markdown.Children.First();

        // Act
        // Raw HTML after the paragraph is joined with it, so the paragraph no longer ends a block.
        await WriteFileAsync(storage, "blocks.md", "First.\n<p>Second.</p>");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Assert
        var after = markdown.Children.First();
        var html = Assert.IsType<HtmlSegment>(after.Value);
        Assert.Equal(((HtmlSegment)before.Value).Html, html.Html);
        Assert.False(html.EndsWithBlock);
        Assert.NotEqual(before.Key, after.Key);
        Assert.NotSame(before.Value, html);
    }

    [Fact]
    public async Task WhenPageIsReloadedWithUnrelatedChange_ThenEmbeddedSubjectIsKept()
    {
        // Arrange
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "embedded-unrelated.md", CreatePageWithMotor("# First heading", targetSpeed: 1000));
        var markdown = CreateMarkdownFile(serviceProvider, storage, "embedded-unrelated.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        var motor = Assert.IsType<Motor>(markdown.Children["mymotor"]);
        motor.CurrentSpeed = 750;

        // Act
        await WriteFileAsync(storage, "embedded-unrelated.md", CreatePageWithMotor("# Second heading", targetSpeed: 1000));
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Assert
        Assert.Same(motor, markdown.Children["mymotor"]);
        Assert.Equal(750, motor.CurrentSpeed);
        Assert.Contains(markdown.Children.Values.OfType<HtmlSegment>(), segment => segment.Html.Contains("Second heading"));
    }

    [Fact]
    public async Task WhenPageIsReloadedWithChangedBlockProperty_ThenEmbeddedSubjectIsUpdatedInPlace()
    {
        // Arrange
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        await WriteFileAsync(storage, "embedded-property.md", CreatePageWithMotor("# Heading", targetSpeed: 1000));
        var markdown = CreateMarkdownFile(serviceProvider, storage, "embedded-property.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        var motor = Assert.IsType<Motor>(markdown.Children["mymotor"]);
        motor.CurrentSpeed = 750;

        // Act
        await WriteFileAsync(storage, "embedded-property.md", CreatePageWithMotor("# Heading", targetSpeed: 2000));
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Assert
        Assert.Same(motor, markdown.Children["mymotor"]);
        Assert.Equal(2000, motor.TargetSpeed);
        Assert.Equal("MyMotor", motor.Name);
        Assert.Equal(750, motor.CurrentSpeed);
    }

    [Fact]
    public async Task WhenPageIsReloadedWithDifferentBlockType_ThenEmbeddedSubjectIsReplaced()
    {
        // Arrange: the block has no arguments, because a removed argument replaces the subject as well,
        // and the type must be the only reason here.
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        var motorContent = $"""
            # Heading

            :: {typeof(Motor).FullName}#mymotor
            ::
            """;
        await WriteFileAsync(storage, "embedded-type.md", motorContent);
        var markdown = CreateMarkdownFile(serviceProvider, storage, "embedded-type.md");
        await markdown.OnFileChangedAsync(CancellationToken.None);

        var motor = Assert.IsType<Motor>(markdown.Children["mymotor"]);

        // Act
        var content = $"""
            # Heading

            :: {typeof(FluentStorageContainer).FullName}#mymotor StorageType=inmemory
            ::
            """;
        await WriteFileAsync(storage, "embedded-type.md", content);
        await markdown.OnFileChangedAsync(CancellationToken.None);

        // Assert
        Assert.NotSame(motor, markdown.Children["mymotor"]);
        Assert.IsType<FluentStorageContainer>(markdown.Children["mymotor"]);
    }

    private static string CreatePageWithMotor(string heading, int targetSpeed) => $"""
        {heading}

        :: {typeof(Motor).FullName}#mymotor Name=MyMotor TargetSpeed={targetSpeed}
        ::
        """;

    private static async Task<(FluentStorageContainer storage, IServiceProvider serviceProvider)> CreateInMemoryStorageAsync()
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(Motor).Assembly);
        typeProvider.AddAssembly(typeof(FluentStorageContainer).Assembly);
        typeProvider.AddAssembly(typeof(EmbeddedSecretDevice).Assembly);
        typeProvider.AddAssembly(typeof(HomeBlaze.Components.Card).Assembly);
        var typeRegistry = new SubjectTypeRegistry(typeProvider);

        // The context of the application: an embedded subject is updated through the configuration
        // properties of its registry entry when its page is reloaded.
        var services = new ServiceCollection();
        var context = SubjectContextFactory.Create(services);

        services.AddSingleton(typeProvider);
        services.AddSingleton(typeRegistry);
        services.AddSingleton<IInterceptorSubjectContext>(context);
        services.AddSingleton<SubjectFactory>();
        services.AddSingleton<ConfigurableSubjectSerializer>();
        services.AddSingleton<EventBus>();
        services.AddSingleton<RootManager>();
        services.AddSingleton(sp => new SubjectPathResolver(context, () => sp.GetRequiredService<RootManager>().Root));
        services.AddSingleton<MarkdownContentParser>();

        var serviceProvider = services.BuildServiceProvider();
        var serializer = serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>();

        var storage = new FluentStorageContainer(typeRegistry, serializer, serviceProvider);
        storage.StorageType = "inmemory";
        await storage.ConnectAsync(CancellationToken.None);
        return (storage, serviceProvider);
    }

    /// <summary>
    /// Creates the graph /Devices/motor (the given device, by default a motor with CurrentSpeed 750) and /Docs/page.md
    /// with the given page content.
    /// </summary>
    private static async Task<MarkdownFile> CreatePageInGraphAsync(string content, IInterceptorSubject? device = null)
    {
        device ??= new Motor { CurrentSpeed = 750 };
        var (storage, serviceProvider) = await CreateInMemoryStorageAsync();
        var context = serviceProvider.GetRequiredService<IInterceptorSubjectContext>();
        await WriteFileAsync(storage, "Docs/page.md", content);

        VirtualFolder? root = null;
        var pathResolver = new SubjectPathResolver(context, () => root);
        var parser = new MarkdownContentParser(
            serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>(), pathResolver, serviceProvider.GetRequiredService<TypeProvider>());
        var markdown = new MarkdownFile(storage, "Docs/page.md", parser, serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>());

        root = new VirtualFolder(storage, "");
        ((IInterceptorSubject)root).Context.AddFallbackContext(context);
        root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Devices"] = new VirtualFolder(storage, "Devices/")
            {
                Children = new Dictionary<string, IInterceptorSubject> { ["motor"] = device }
            },
            ["Docs"] = new VirtualFolder(storage, "Docs/")
            {
                Children = new Dictionary<string, IInterceptorSubject> { ["page.md"] = markdown }
            }
        };

        await markdown.OnFileChangedAsync(CancellationToken.None);
        return markdown;
    }

    private static MarkdownFile CreateMarkdownFile(IServiceProvider serviceProvider, FluentStorageContainer storage, string path)
    {
        var parser = serviceProvider.GetRequiredService<MarkdownContentParser>();
        var serializer = serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>();
        return new MarkdownFile(storage, path, parser, serializer);
    }

    private static async Task<string> ReadStoredPageAsync(MarkdownFile markdown)
    {
        await using var stream = await markdown.ReadAsync(CancellationToken.None);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    private static async Task WriteFileAsync(FluentStorageContainer storage, string path, string content)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        await storage.WriteBlobAsync(path, stream, CancellationToken.None);
    }
}

[InterceptorSubject]
public partial class EmbeddedSecretDevice : IConfigurable
{
    [Configuration]
    public partial string? Host { get; set; }

    [Configuration(IsSecret = true)]
    public partial string? Password { get; set; }

    /// <summary>A plain property, which a page shows nothing of.</summary>
    public string PlainNote => "plain " + Password;

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

[InterceptorSubject]
public partial class SecretSlotHost : IConfigurable
{
    public SecretSlotHost()
    {
        Gateways = [];
    }

    [Slot("Gateway")]
    public partial EmbeddedSecretDevice[] Gateways { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
