namespace Markwardt.AutoRemote.Tests.Unit;

[Collection("Headless")]
public sealed class ViewTests(HeadlessFixture fixture)
{
    private readonly Mock<IServerConnection> connection = AnsweringServer();

    private static Mock<IServerConnection> AnsweringServer()
    {
        Mock<IServerConnection> server = new();
        server.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [] });
        return server;
    }

    private readonly string markdownSample = """
        # Title

        Some *italic*, **bold**, ~~gone~~, `code` and [a link](https://example.com).

        > quoted

        - one
        - [x] done
          - nested

        1. first
        2. second

        ```csharp
        int x = 1;
        ```

        | A | B |
        |---|---|
        | 1 | 2 |

        ---
        """;

    private string FlattenInlines(InlineCollection inlines) => string.Concat(inlines.Select(inline => inline switch
    {
        Run run => run.Text,
        Span span => FlattenInlines(span.Inlines),
        _ => string.Empty,
    }));

    private async Task<(int Texts, int Grids, string Text)> RenderMarkdown(string? source) => await fixture.Run(() =>
    {
        MarkdownView view = new() { Source = source };
        Window window = new() { Width = 390, Height = 800, Content = view };
        window.Show();
        List<SelectableTextBlock> texts = view.GetVisualDescendants().OfType<SelectableTextBlock>().ToList();
        int grids = view.GetVisualDescendants().OfType<Grid>().Count();
        string text = string.Join('|', texts.Select(block => block.Inlines is { Count: > 0 } ? FlattenInlines(block.Inlines) : block.Text));
        window.Close();
        return (texts.Count, grids, text);
    });

    [Theory]
    [InlineData(390)]
    [InlineData(1000)]
    public async Task EnvironmentView_OffersNoContextSettingsForLocalModelsSinceOllamaIsConfiguredOnTheSystem(int width)
    {
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment { NewWorkspaces = new WorkspaceDefaults { LocalRun = new RunChoice { Model = "a" } } });

        (string[] models, string[] words, bool password, string[] problems) = await fixture.Run(() =>
        {
            EnvironmentViewModel model = new(connection.Object);
            model.Load().GetAwaiter().GetResult();
            Window window = new() { Width = width, Height = 1400, Content = new EnvironmentView { DataContext = model } };
            window.Show();
            Expand(window);
            window.UpdateLayout();
            string[] models = [.. window.GetVisualDescendants().OfType<ComboBox>().Where(box => box.IsEffectivelyVisible && box.IsEditable).Select(box => box.Text ?? string.Empty)];
            string[] words =
            [
                .. window.GetVisualDescendants().OfType<CheckBox>().Where(box => box.IsEffectivelyVisible).Select(box => box.Content?.ToString() ?? string.Empty),
                .. window.GetVisualDescendants().OfType<NumericUpDown>().Where(field => field.IsEffectivelyVisible).Select(field => field.PlaceholderText ?? string.Empty)
            ];
            bool password = window.GetVisualDescendants().OfType<TextBox>().Any(box => box.PlaceholderText == "Password");
            string[] problems = [.. window.GetVisualDescendants().OfType<ComboBox>().Where(box => box.IsEffectivelyVisible && box.IsEditable && box.Bounds.Width < 150).Select(box => $"{box.Text} is {box.Bounds.Width} wide")];
            window.Close();
            return (models, words, password, problems);
        });

        Assert.Contains("a", models);
        Assert.DoesNotContain(words, word => word.Contains("context", StringComparison.OrdinalIgnoreCase));
        Assert.False(password);
        Assert.Empty(problems);
    }

    [Fact]
    public async Task HomeView_ShowsWorkWaitingForTheLocalAiInTheStatusLineUntilNothingWaits()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = AiService.Local };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace], Queued = [workspace.Id] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetQueuedWork(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new QueueStatus { Position = 1 });

        (bool shown, bool marked, bool gone) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(workspace.Id).GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Border Banner() => window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "StatusLine");
            bool shown = Banner().IsEffectivelyVisible && Banner().GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Waiting for Local AI, position 1");
            bool marked = model.Entries.Any(entry => entry.IsQueued && entry.Detail.StartsWith("Waiting for Local AI", StringComparison.Ordinal));
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = workspace.Id });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            bool gone = !Banner().IsEffectivelyVisible;
            window.Close();
            return (shown, marked, gone);
        });

        Assert.True(shown);
        Assert.True(marked);
        Assert.True(gone);
    }

    private void Expand(Window window)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        foreach (StackPanel tab in window.GetVisualDescendants().OfType<StackPanel>().Where(panel => panel.Name?.EndsWith("Settings", StringComparison.Ordinal) == true || panel.Name?.EndsWith("Provider", StringComparison.Ordinal) == true))
        {
            tab.IsVisible = true;
        }

        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        foreach (Expander section in window.GetVisualDescendants().OfType<Expander>())
        {
            section.IsExpanded = true;
        }

        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public async Task Matches_MarkTheFoundTextInTheRenderedBlocks()
    {
        (string plain, List<string> marked) = await fixture.Run(() =>
        {
            MarkdownView view = new() { Source = "# Title\n\nsome **bold** text and bold again" };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            string plain = view.PlainText;
            view.Matches = new TextMatches { Starts = [plain.IndexOf("bold", StringComparison.Ordinal), plain.LastIndexOf("bold", StringComparison.Ordinal)], Length = 4, Current = 1 };
            List<string> marked = view.GetVisualDescendants().OfType<SelectableTextBlock>().SelectMany(block => block.Inlines!.OfType<Span>().SelectMany(span => span.Inlines).Concat(block.Inlines!).OfType<Run>()).Where(run => run.Background is not null && run.Text == "bold").Select(run => run.Text!).ToList();
            window.Close();
            return (plain, marked);
        });

        Assert.Equal("Title\nsome bold text and bold again\n", plain);
        Assert.Equal(2, marked.Count);
    }

    private readonly string foldable = "# One\n\nfirst body\n\n## Two\n\nsecond body\n\n### Three\n\nthird body\n\n## Four\n\nfourth body\n\n# Five\n\nfifth body";

    private async Task<T> Fold<T>(bool collapsible, Func<MarkdownView, List<Button>, T> act) => await fixture.Run(() =>
    {
        MarkdownView view = new() { Source = foldable, Collapsible = collapsible };
        Window window = new() { Width = 390, Height = 800, Content = view };
        window.Show();
        T result = act(view, [.. view.GetVisualDescendants().OfType<Button>()]);
        window.Close();
        return result;
    });

    private List<string> VisibleText(MarkdownView view) => [.. view.GetVisualDescendants().OfType<SelectableTextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? FlattenInlines(block.Inlines!))];

    [Fact]
    public async Task Collapsible_GivesEveryHeadingAFoldThatHidesItsContentUpToTheNextHeadingOfTheSameOrAHigherLevel()
    {
        (int folds, List<string> before, List<string> afterTwo, List<string> afterOne) = await Fold(true, (view, buttons) =>
        {
            List<string> before = VisibleText(view);
            buttons[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            List<string> afterTwo = VisibleText(view);
            buttons[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            return (buttons.Count, before, afterTwo, VisibleText(view));
        });

        Assert.Equal(5, folds);
        Assert.Contains("third body", before);
        Assert.DoesNotContain("second body", afterTwo);
        Assert.DoesNotContain("third body", afterTwo);
        Assert.Contains("fourth body", afterTwo);
        Assert.DoesNotContain("fourth body", afterOne);
        Assert.Contains("fifth body", afterOne);
        Assert.Contains("Five", afterOne);
    }

    [Fact]
    public async Task Collapsible_IsOffByDefaultSoChatMarkdownHasNoFolds()
    {
        int folds = await Fold(false, (_, buttons) => buttons.Count);

        Assert.Equal(0, folds);
    }

    [Fact]
    public async Task AllCollapsed_CollapsesAndExpandsEveryHeadingAndFollowsTheFoldsOneByOne()
    {
        (List<string> collapsed, bool afterOpening, List<string> expanded, bool afterFolding) = await Fold(true, (view, buttons) =>
        {
            view.AllCollapsed = true;
            List<string> collapsed = VisibleText(view);
            buttons[3].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            bool afterOpening = view.AllCollapsed;
            view.AllCollapsed = true;
            view.AllCollapsed = false;
            List<string> expanded = VisibleText(view);
            foreach (Button button in buttons)
            {
                if (view.AllCollapsed)
                {
                    break;
                }

                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }

            return (collapsed, afterOpening, expanded, view.AllCollapsed);
        });

        Assert.DoesNotContain("first body", collapsed);
        Assert.False(afterOpening);
        Assert.Contains("fourth body", expanded);
        Assert.Contains("third body", expanded);
        Assert.True(afterFolding);
    }

    [Fact]
    public async Task Matches_ExpandTheFoldsAroundTheCurrentMatchWhenNavigatingAndKeepTheOthersCollapsedAcrossRenders()
    {
        (List<string> visible, bool all) = await Fold(true, (view, _) =>
        {
            view.AllCollapsed = true;
            int at = view.PlainText.IndexOf("third", StringComparison.Ordinal);
            view.Matches = new TextMatches { Starts = [at], Length = 5, Current = 0, Navigate = true };
            return (VisibleText(view), view.AllCollapsed);
        });

        Assert.Contains("third body", visible);
        Assert.Contains("second body", visible);
        Assert.DoesNotContain("fourth body", visible);
        Assert.DoesNotContain("fifth body", visible);
        Assert.False(all);
    }

    [Fact]
    public async Task Source_RendersEveryKindOfBlock()
    {
        (int texts, int grids, string text) = await RenderMarkdown(markdownSample);

        Assert.True(texts >= 10);
        Assert.True(grids >= 2);
        Assert.Contains("Title", text);
        Assert.Contains("int x = 1;", text);
        Assert.Contains("italic", text);
        Assert.Contains("nested", text);
        Assert.Contains("second", text);
    }

    [Theory]
    [InlineData("before\n\n```\n```")]
    [InlineData("before\n\n```bash")]
    [InlineData("before\n\n~~~\n~~~")]
    [InlineData("before\n\n$$")]
    public async Task Source_ShowsTheRestOfADocumentWithAnEmptyCodeBlock(string source)
    {
        (int _, int _, string text) = await RenderMarkdown(source);

        Assert.Contains("before", text);
    }

    [Fact]
    public async Task Source_ShowsEntitiesAsTheirCharactersAndDollarSignsAsWritten()
    {
        (int _, int _, string text) = await RenderMarkdown("a &lt; b &amp;&amp; 5&nbsp;MB, use $PATH$ or pay $5$ now");

        Assert.Contains("a < b && 5\u00a0MB, use $PATH$ or pay $5$ now", text.Replace("|", string.Empty));
    }

    [Fact]
    public async Task Source_ShowsTextNestedTooDeeplyToLayOutAsItIs()
    {
        string source = new string('>', 300) + " deep";

        (int _, int _, string text) = await RenderMarkdown(source);

        Assert.Contains("deep", text);
    }

    [Fact]
    public async Task Source_NullOrEmptyRendersNothing()
    {
        Assert.Equal(0, (await RenderMarkdown(null)).Texts);
        Assert.Equal(0, (await RenderMarkdown(string.Empty)).Texts);
    }

    private async Task<(int Runs, int Colored, string Text)> RenderFile(FileContent? file) => await fixture.Run(() =>
    {
        SyntaxView view = new() { File = file };
        Window window = new() { Width = 390, Height = 800, Content = view };
        window.Show();
        SelectableTextBlock? block = view.GetVisualDescendants().OfType<SelectableTextBlock>().FirstOrDefault();
        int runs = block?.Inlines?.Count ?? 0;
        int colored = block?.Inlines?.OfType<Run>().Count(run => run.IsSet(TextElement.ForegroundProperty)) ?? 0;
        string text = block is null ? string.Empty : block.Inlines is { Count: > 0 } ? FlattenInlines(block.Inlines) : block.Text ?? string.Empty;
        window.Close();
        return (runs, colored, text);
    });

    [Fact]
    public async Task SyntaxView_ColorsARecognizedLanguageAndKeepsTheText()
    {
        (int runs, int colored, string text) = await RenderFile(new FileContent { Path = "a.cs", Text = "public int X = 1; // c" });

        Assert.True(runs > colored);
        Assert.True(colored >= 4);
        Assert.Equal("public int X = 1; // c", text);
    }

    [Fact]
    public async Task SyntaxView_ShowsAnUnrecognizedFileAsPlainText()
    {
        (int runs, int colored, string text) = await RenderFile(new FileContent { Path = "a.txt", Text = "public int" });

        Assert.Equal(0, runs);
        Assert.Equal(0, colored);
        Assert.Equal("public int", text);
        Assert.Equal(0, (await RenderFile(null)).Runs);
    }

    [Fact]
    public async Task SyntaxView_ShowsLineNumbersAndMarksMatches()
    {
        (string gutter, int marked) = await fixture.Run(() =>
        {
            SyntaxView view = new() { File = new FileContent { Path = "a.cs", Text = "int a;\nint b;\n" }, Matches = new TextMatches { Starts = [4, 11], Length = 1, Current = 1 } };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            string numbers = view.GetVisualDescendants().OfType<TextBlock>().First(block => block is not SelectableTextBlock).Text ?? string.Empty;
            int highlighted = view.GetVisualDescendants().OfType<SelectableTextBlock>().First().Inlines!.OfType<Run>().Count(run => run.Background is not null);
            window.Close();
            return (numbers, highlighted);
        });

        Assert.Equal("1\n2\n3", gutter);
        Assert.Equal(2, marked);
    }

    private bool Shows<TView>(UserControl view, object model)
        where TView : Control
    {
        view.DataContext = model;
        Window window = new() { Width = 390, Height = 800, Content = view };
        window.Show();
        bool found = window.GetVisualDescendants().OfType<TView>().Any() || view is TView;
        window.Close();
        return found;
    }

    [Fact]
    public async Task ConnectView_Builds() => Assert.True(await fixture.Run(() => Shows<ConnectView>(new ConnectView(), new ConnectViewModel(new Mock<IServerConnection.IFactory>().Object, null, "v"))));

    [Fact]
    public async Task ConnectView_ShowsAButtonForTheLocalServerAndNoneWithoutOne()
    {
        Mock<ILocalServers> locals = new();
        locals.Setup(x => x.Find(It.IsAny<CancellationToken>())).ReturnsAsync([new LocalServer { Port = 5000, Version = "1.0.0" }]);
        ConnectViewModel model = new(new Mock<IServerConnection.IFactory>().Object, null, "v", locals.Object);
        Task watching = model.Watch();

        for (int attempt = 0; attempt < 250 && !model.HasLocalServers; attempt++)
        {
            await Task.Delay(20);
        }

        string[] withLocal = await fixture.Run(() => ConnectButtons(model));
        string[] without = await fixture.Run(() => ConnectButtons(new ConnectViewModel(new Mock<IServerConnection.IFactory>().Object, null, "v")));
        model.Stop();
        await watching;

        Assert.Equal(["Connect to Local Server", "Connect"], withLocal);
        Assert.Equal(["Connect"], without);
    }

    private string[] ConnectButtons(ConnectViewModel model)
    {
        ConnectView view = new() { DataContext = model };
        Window window = new() { Width = 390, Height = 800, Content = view };
        window.Show();
        string[] buttons = [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => $"{button.Content}")];
        window.Close();
        return buttons;
    }

    [Fact]
    public async Task OfflineView_OffersToRetryUnlessItIsConnectingAndToChangeTheServer()
    {
        (string[] failed, string[] connecting) = await fixture.Run(() =>
        {
            string[] Buttons(OfflineViewModel model)
            {
                Window window = new() { Width = 360, Height = 700, Content = new OfflineView { DataContext = model } };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                string[] buttons = [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => $"{button.Content}")];
                window.Close();
                return buttons;
            }

            OfflineViewModel failed = new();
            failed.Fail("refused");
            OfflineViewModel connecting = new();
            connecting.Begin();
            return (Buttons(failed), Buttons(connecting));
        });

        Assert.Equal(["Retry", "Change Server"], failed);
        Assert.Equal(["Change Server"], connecting);
    }

    [Fact]
    public async Task NewWorkspaceView_Builds() => Assert.True(await fixture.Run(() => Shows<NewWorkspaceView>(new NewWorkspaceView(), new NewWorkspaceViewModel(connection.Object))));

    [Fact]
    public async Task HomeView_BuildsEmptyAndWithWorkspace()
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", GroupId = group.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [group], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [new ChatMessage { Role = MessageRole.User, Text = "hi" }, new ChatMessage { Role = MessageRole.Assistant, Text = "hello" }] });
        connection.Setup(x => x.ListFiles(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [new FileEntry { Name = "a.txt", Path = "a.txt", IsFolder = false, Size = 1 }] });

        Assert.True(await fixture.Run(() => Shows<HomeView>(new HomeView(), new HomeViewModel(connection.Object))));
        Assert.True(await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(workspace.Id).GetAwaiter().GetResult();
            model.Active!.ShowFilesCommand.Execute(null);
            model.BeginDeleteCommand.Execute(null);
            return Shows<HomeView>(new HomeView(), model);
        }));
        Assert.True(await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(workspace.Id).GetAwaiter().GetResult();
            model.Active!.ToggleSettingsCommand.Execute(null);
            model.IsDrawerOpen = true;
            model.BeginRenameEntryCommand.Execute(new DrawerEntry { Group = group });
            return Shows<HomeView>(new HomeView(), model);
        }));
        Assert.True(await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(workspace.Id).GetAwaiter().GetResult();
            model.BeginMoveEntryCommand.Execute(new DrawerEntry { Workspace = workspace });
            return Shows<HomeView>(new HomeView(), model);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HomeView_ShowsEqualTabsAGearAtTheTopRightAndTurnsTheTopBarAccentBlueWhileTheAiWorks(bool working)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [], Working = working });

        (string[] labels, double[] widths, bool accented, bool paintedAccent, bool statusText, bool gearAtTopRight) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            List<Button> tabs = [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("tab") && button.IsEffectivelyVisible)];
            string[] labels = [.. tabs.Select(tab => tab.Content?.ToString() ?? string.Empty)];
            double[] widths = [.. tabs.Select(tab => Math.Round(tab.Bounds.Width))];
            Border topBar = window.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("topbar"));
            bool accented = topBar.Classes.Contains("working");
            bool paintedAccent = topBar.Background is Avalonia.Media.ISolidColorBrush brush && brush.Color == Avalonia.Media.Color.Parse("#007ACC");
            bool statusText = window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text is "AI is waiting" or "AI is working...");
            Button gear = topBar.GetVisualDescendants().OfType<Button>().Single(button => button.Content?.ToString() == "\u2699\uFE0E");
            bool gearAtTopRight = gear.IsVisible && Avalonia.VisualExtensions.TranslatePoint(gear, new Avalonia.Point(0, 0), window)!.Value.X > window.Width / 2;
            window.Close();
            return (labels, widths, accented, paintedAccent, statusText, gearAtTopRight);
        });

        Assert.Equal(["Chat", "Files", "Script", "Activity"], labels);
        Assert.Single(widths.Distinct());
        Assert.True(gearAtTopRight);
        Assert.Equal(working, accented);
        Assert.Equal(working, paintedAccent);
        Assert.False(statusText);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task HomeView_SettingsWarnThatASandboxIsPartialOnlyWhereItIsAndItIsOn(bool partial, bool sandboxed, bool warned)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace], IsSandboxPartial = partial });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { IsSandboxed = sandboxed, Instructions = "be brief" });

        bool shown = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            model.Active!.ToggleSettingsCommand.Execute(null);
            Expand(window);

            for (int attempt = 0; attempt < 100 && model.Active.Settings.Instructions.Length == 0; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool shown = window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Name == "SandboxWarning" && block.IsEffectivelyVisible);
            window.Close();
            return shown;
        });

        Assert.Equal(warned, shown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EnvironmentView_WarnsThatASandboxIsPartialOnlyWhereItIs(bool partial)
    {
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment { NewWorkspaces = new WorkspaceDefaults { IsSandboxed = true } });
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [], IsSandboxPartial = partial });

        bool shown = await fixture.Run(() =>
        {
            EnvironmentViewModel model = new(connection.Object);
            model.Load().GetAwaiter().GetResult();
            Window window = new() { Width = 700, Height = 1400, Content = new EnvironmentView { DataContext = model } };
            window.Show();
            Expand(window);
            bool shown = window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Name == "SandboxWarning" && block.IsEffectivelyVisible);
            window.Close();
            return shown;
        });

        Assert.Equal(partial, shown);
    }

    [Fact]
    public async Task HomeView_SwitchingWorkspacesWithSettingsOpenChangesNeithersSettings()
    {
        WorkspaceInfo tracked = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = AiService.Codex, IsTracked = true };
        WorkspaceInfo other = new() { Id = Guid.NewGuid(), Folder = "/work/two", Service = AiService.Codex, IsTracked = false };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [tracked, other] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        TaskCompletionSource<WorkspaceSettings> slow = new();
        connection.Setup(x => x.GetWorkspaceSettings(tracked.Id, It.IsAny<CancellationToken>())).Returns(slow.Task);
        connection.Setup(x => x.GetWorkspaceSettings(other.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { Service = AiService.Codex, IsTracked = false, Effort = "low", Model = "luna" });

        (bool pending, bool tracking, string? effort, bool? shown) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(other.Id).GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            model.Active!.ToggleSettingsCommand.Execute(null);
            Expand(window);
            WorkspaceViewModel first = model.Active;
            model.Start(tracked.Id).GetAwaiter().GetResult();
            model.SelectedEntry = model.Entries.First(entry => entry.Workspace?.Id == tracked.Id);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            model.Active!.ToggleSettingsCommand.Execute(null);
            Expand(window);
            WorkspaceViewModel second = model.Active;
            model.SelectedEntry = model.Entries.First(entry => entry.Workspace?.Id == other.Id);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            model.SelectedEntry = model.Entries.First(entry => entry.Workspace?.Id == tracked.Id);
            Expand(window);
            slow.SetResult(new WorkspaceSettings { Service = AiService.Codex, IsTracked = true, Effort = "high", Model = "sol" });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            foreach (Guid next in new[] { other.Id, tracked.Id, other.Id, tracked.Id })
            {
                model.SelectedEntry = model.Entries.First(entry => entry.Workspace?.Id == next);
                Expand(window);
            }

            bool? shown = window.GetVisualDescendants().OfType<CheckBox>().Single(item => item.Name == "TrackingBox" && item.IsEffectivelyVisible).IsChecked;
            window.Close();
            return (first.Settings.HasPending || second.Settings.HasPending, second.Settings.IsTracked, second.Settings.Run.SelectedEffort?.Value, shown);
        });

        Assert.Equal((false, true, "high", true), (pending, tracking, effort, shown));
    }

    [Fact]
    public async Task HomeView_SettingsShowTheLockedProviderAndOneControlForEachSetting()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", Service = AiService.Codex };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { Service = AiService.Codex, Model = "sol", Effort = "low", IsSandboxed = true, Instructions = "be brief", Descriptors = new Dictionary<string, string> { ["Model"] = "GPT 5.6" } });

        (int choiceBoxes, int toggles, int numbers, bool providerShown, bool instructionsShown, bool detailShown, string capability) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            model.Active!.ToggleSettingsCommand.Execute(null);
            Expand(window);

            for (int attempt = 0; attempt < 100 && model.Active.Settings.Instructions.Length == 0; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            int choiceBoxes = window.GetVisualDescendants().OfType<ComboBox>().Count(box => box.IsEffectivelyVisible);
            int toggles = window.GetVisualDescendants().OfType<CheckBox>().Count(item => item.IsEffectivelyVisible);
            int numbers = window.GetVisualDescendants().OfType<NumericUpDown>().Count(item => item.IsEffectivelyVisible);
            TextBlock[] texts = [.. window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible)];
            bool providerShown = texts.Any(block => block.Text == "OpenAI Codex");
            bool instructionsShown = window.GetVisualDescendants().OfType<TextBox>().Any(box => box.IsEffectivelyVisible && box.Text == "be brief");
            bool detailShown = texts.Any(block => block.Text == "GPT 5.6");
            string capability = model.Active.Settings.Run.SelectedModel!.Name;
            window.Close();
            return (choiceBoxes, toggles, numbers, providerShown, instructionsShown, detailShown, capability);
        });

        Assert.Equal(2, choiceBoxes);
        Assert.Equal(5, toggles);
        Assert.Equal(1, numbers);
        Assert.True(providerShown);
        Assert.True(instructionsShown);
        Assert.True(detailShown);
        Assert.Equal("Sol", capability);
    }

    private (bool Header, string[] Messages) ErrorPanel(WorkspaceInfo workspace, int expected)
    {
        HomeViewModel model = new(connection.Object);
        model.Start().GetAwaiter().GetResult();
        HomeView view = new() { DataContext = model };
        Window window = new() { Width = 900, Height = 900, Content = view };
        window.Show();
        model.Active!.ToggleSettingsCommand.Execute(null);

        for (int attempt = 0; attempt < 100 && model.Active.Errors.Entries.Count != expected; attempt++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }

        Expand(window);
        TextBlock[] texts = [.. window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible)];
        bool header = texts.Any(block => block.Text == "Errors" && block.Classes.Contains("group"));
        string[] messages = [.. texts.Where(block => block is SelectableTextBlock).Select(block => block.Text ?? string.Empty)];
        window.Close();
        return (header, messages);
    }

    [Fact]
    public async Task HomeView_SettingsListTheErrorsOfTheWorkspaceWithTheirTimesAndHaveNoSectionWithoutOne()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.GetErrors(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([new ErrorEntry { Time = DateTimeOffset.UtcNow, Message = "Codex could not be started" }, new ErrorEntry { Time = DateTimeOffset.UtcNow - TimeSpan.FromDays(3), Message = "Rate limit reached" }]);

        (bool header, string[] messages) = await fixture.Run(() => ErrorPanel(workspace, 2));

        Assert.True(header);
        Assert.Equal(["Codex could not be started", "Rate limit reached"], messages);

        connection.Setup(x => x.GetErrors(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        (bool emptyHeader, string[] noMessages) = await fixture.Run(() => ErrorPanel(workspace, 0));

        Assert.False(emptyHeader);
        Assert.Empty(noMessages);
    }

    [Fact]
    public async Task HomeView_ChatHasAToggleForTheWorkOfTheAiNextToAutoScrollAndShowsThatWorkDimmed()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", ShowWork = true };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory
        {
            ShowWork = true,
            Messages = [new ChatMessage { Role = MessageRole.User, Text = "list files" }, new ChatMessage { Role = MessageRole.Assistant, Text = "shell: ls -la", IsWork = true, Time = DateTimeOffset.UtcNow }, new ChatMessage { Role = MessageRole.Assistant, Text = "Found three files.", Time = DateTimeOffset.UtcNow }]
        });

        (bool toggled, bool leftOfAutoScroll, bool jumpLeftOfBoth, string[] dimmed, string[] normal, bool turnedOff) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 900, Content = view };
            window.Show();

            for (int attempt = 0; attempt < 100 && model.Active!.Chat.Messages.Count < 3; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Avalonia.Controls.Primitives.ToggleButton[] buttons = [.. window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Where(button => button.IsEffectivelyVisible)];
            Avalonia.Controls.Primitives.ToggleButton work = buttons.Single(button => $"{ToolTip.GetTip(button)}".StartsWith("Show the work of the AI", StringComparison.Ordinal));
            Avalonia.Controls.Primitives.ToggleButton auto = buttons.First(button => $"{ToolTip.GetTip(button)}" == "Auto scroll to new messages");
            bool checkedNow = work.IsChecked == true;
            ScrollSafeTextBlock[] texts = [.. window.GetVisualDescendants().OfType<ScrollSafeTextBlock>().Where(block => block.IsEffectivelyVisible)];
            string[] dim = [.. texts.Where(block => block.Foreground is Avalonia.Media.ISolidColorBrush { Color.R: 0x96 }).Select(block => block.Text ?? string.Empty)];
            string[] other = [.. texts.Where(block => block.Foreground is not Avalonia.Media.ISolidColorBrush { Color.R: 0x96 } && !string.IsNullOrEmpty(block.Text)).Select(block => block.Text!)];
            bool left = ReferenceEquals(work.Parent, auto.Parent) && work.Bounds.X < auto.Bounds.X;
            TouchButton jump = window.GetVisualDescendants().OfType<TouchButton>().Single(button => button.Name == "PreviousInputButton" && button.IsEffectivelyVisible);
            bool jumpLeft = ReferenceEquals(jump.Parent, work.Parent) && jump.Bounds.Right <= work.Bounds.X && Math.Abs(jump.Bounds.Y - work.Bounds.Y) < 0.5 && Math.Abs(jump.Bounds.Width - work.Bounds.Width) < 0.5 && Math.Abs(jump.Bounds.Height - work.Bounds.Height) < 0.5;
            model.Active!.Chat.ShowWork = false;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool off = work.IsChecked != true;
            window.Close();
            return (checkedNow, left, jumpLeft, dim, other, off);
        });

        Assert.True(toggled);
        Assert.True(leftOfAutoScroll);
        Assert.True(jumpLeftOfBoth);
        Assert.Equal(["shell: ls -la"], dimmed);
        Assert.Equal(["list files"], normal);
        Assert.True(turnedOff);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task HomeView_ShowsTheNoteOfAnAutomaticallyStoppedLoopInTheChatAsAnEntryOfItsOwn(int width)
    {
        string message = "The loop was automatically stopped: its last 3 runs changed nothing and it has no interval.";
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory
        {
            Messages = [new ChatMessage { Role = MessageRole.User, Text = "fix the sign in" }, new ChatMessage { Role = MessageRole.Assistant, Text = "Done." }, new ChatMessage { Role = MessageRole.Assistant, Text = message, IsNotice = true, Time = DateTimeOffset.UtcNow }]
        });

        (string[] written, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);

            for (int attempt = 0; attempt < 100 && !screen.Window.GetVisualDescendants().OfType<Border>().Any(border => border.Name == "NoticeEntry"); attempt++)
            {
                screen.Settle();
                Thread.Sleep(10);
            }

            Border entry = screen.Named<Border>("NoticeEntry");
            string[] texts = [.. entry.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty)];
            return (texts, screen.Misplaced(entry));
        });

        Assert.Equal(message, written.First());
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task HomeView_ShowsTheAnswerOfASpeculationAsAQuestionResponseWithItsQuestion(int width)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory
        {
            Messages = [new ChatMessage { Role = MessageRole.User, Text = "fix the sign in" }, new ChatMessage { Role = MessageRole.Assistant, Text = "It is the cache.", IsResponse = true, Question = "why is it slow?", Time = DateTimeOffset.UtcNow }]
        });

        (string[] written, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);

            for (int attempt = 0; attempt < 100 && !screen.Window.GetVisualDescendants().OfType<Border>().Any(border => border.Name == "ResponseEntry"); attempt++)
            {
                screen.Settle();
                Thread.Sleep(10);
            }

            Border entry = screen.Named<Border>("ResponseEntry");
            string[] texts = [.. entry.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty)];
            return (texts, screen.Misplaced(entry));
        });

        Assert.Equal("Question Response", written.First());
        Assert.Contains("why is it slow?", written);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(360, false, "AutoPauseEntry", "Auto Pause")]
    [InlineData(1280, true, "AutoResumeEntry", "Auto Resume")]
    public async Task HomeView_ShowsAnAutomaticPauseOrResumeInTheChatAsAnEntryOfItsOwn(int width, bool resumed, string name, string label)
    {
        string message = "Paused automatically: the 5h usage window is at 96%, at or past the maximum of 95%.";
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory
        {
            Messages = [new ChatMessage { Role = MessageRole.User, Text = "fix the sign in" }, new ChatMessage { Role = MessageRole.Assistant, Text = message, IsNotice = true, IsAutoPause = !resumed, IsAutoResume = resumed, Time = DateTimeOffset.UtcNow }]
        });

        (string[] written, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);

            for (int attempt = 0; attempt < 100 && !screen.Window.GetVisualDescendants().OfType<Border>().Any(border => border.Name == name); attempt++)
            {
                screen.Settle();
                Thread.Sleep(10);
            }

            Border entry = screen.Named<Border>(name);
            string[] texts = [.. entry.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty)];
            return (texts, screen.Misplaced(entry));
        });

        Assert.Contains(label, written);
        Assert.Contains(message, written);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(360, true, true)]
    [InlineData(1280, true, false)]
    [InlineData(1280, false, false)]
    public async Task HomeView_ShowsThePauseOfTheUserAsAnEntryThatOffersToResumeOnlyWhileTheWorkspaceIsPaused(int width, bool paused, bool resumeNoteToo)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetAgenda(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new Agenda { IsStopped = paused, IsPaused = paused });
        List<ChatMessage> messages = [new ChatMessage { Role = MessageRole.Assistant, Text = "Paused by you.", IsNotice = true, IsPause = true, Time = DateTimeOffset.UtcNow }];

        if (resumeNoteToo)
        {
            messages.Add(new ChatMessage { Role = MessageRole.Assistant, Text = "Resumed by you.", IsNotice = true, IsResume = true, Time = DateTimeOffset.UtcNow });
            messages.Add(new ChatMessage { Role = MessageRole.Assistant, Text = "Paused by you.", IsNotice = true, IsPause = true, Time = DateTimeOffset.UtcNow.AddSeconds(1) });
        }

        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = messages });

        (string[] visible, int pauses, int resumes, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);

            for (int attempt = 0; attempt < 100 && screen.Window.GetVisualDescendants().OfType<Border>().Count(border => border.Name == "PauseEntry") < messages.Count(message => message.IsPause); attempt++)
            {
                screen.Settle();
                Thread.Sleep(10);
            }

            screen.Settle();
            TouchButton[] buttons = [.. screen.Window.GetVisualDescendants().OfType<TouchButton>().Where(button => button.Name == "PauseResumeButton")];
            Border first = screen.Window.GetVisualDescendants().OfType<Border>().First(border => border.Name == "PauseEntry");
            string[] shown = [.. first.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty)];
            return (shown, buttons.Count(button => button.IsEffectivelyVisible), screen.Window.GetVisualDescendants().OfType<Border>().Count(border => border.Name == "ResumeEntry"), screen.Misplaced(first));
        });

        Assert.Contains("Pause", visible);
        Assert.Contains("Paused by you.", visible);
        Assert.Equal(paused ? 1 : 0, pauses);
        Assert.Equal(resumeNoteToo ? 1 : 0, resumes);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(360, false)]
    [InlineData(1280, true)]
    public async Task HomeView_ShowsAnAutoCommitInTheChatAsAnEntryOfItsOwnWithItsWholeMessage(int width, bool showWork)
    {
        string message = "Make the sign in wait for the server before it gives up, and say which of the two took too long when it does";
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", ShowWork = showWork };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory
        {
            ShowWork = showWork,
            Messages = [new ChatMessage { Role = MessageRole.User, Text = "fix the sign in" }, new ChatMessage { Role = MessageRole.Assistant, Text = "Done." }, new ChatMessage { Role = MessageRole.Assistant, Text = message, IsCommit = true, Time = DateTimeOffset.UtcNow }]
        });

        (string[] written, bool whole, bool inside, string[] problems, int added) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);

            for (int attempt = 0; attempt < 100 && !screen.Window.GetVisualDescendants().OfType<Border>().Any(border => border.Name == "CommitEntry"); attempt++)
            {
                screen.Settle();
                Thread.Sleep(10);
            }

            Border entry = screen.Named<Border>("CommitEntry");
            string[] written = [.. entry.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty)];
            ScrollSafeTextBlock text = entry.GetVisualDescendants().OfType<ScrollSafeTextBlock>().Single();
            bool whole = text.TextLayout.TextLines.Count > 1 && text.Bounds.Height >= text.TextLayout.Height - 0.5;
            bool inside = Avalonia.VisualExtensions.TranslatePoint(entry, new Avalonia.Point(entry.Bounds.Width, 0), screen.Window)!.Value.X <= width;
            string[] problems = screen.Misplaced(entry);
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = workspace.Id, Message = new ChatMessage { Role = MessageRole.Assistant, Text = "A second one", IsCommit = true } });
            screen.Settle();
            return (written, whole || width > 600, inside, problems, screen.Window.GetVisualDescendants().OfType<Border>().Count(border => border.Name == "CommitEntry"));
        });

        Assert.Equal(["Auto Commit", message], written.Take(2));
        Assert.True(whole);
        Assert.True(inside);
        Assert.Empty(problems);
        Assert.Equal(2, added);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1200)]
    public async Task SendOptions_OffersModelAndEffortStartingAtDefaultAndAMessageShowsWhatWasChosen(int width)
    {
        Guid id = Repository().Id;
        connection.Setup(x => x.ListModels(null, id, It.IsAny<CancellationToken>())).ReturnsAsync(new TestModels().Of(AiService.ClaudeCode, new RunChoice { Model = "sonnet", Effort = "high" }));

        (string[] offered, bool[] enabled, string[] problems, string shown) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width);
            screen.Model.Active!.Chat.Input = "go";
            screen.Model.Active.OpenSendOptionsCommand.Execute(null);
            screen.Settle();
            ComboBox model = Within<ComboBox>(screen, "SendOptionsPanel", "SendOptionsModel");
            ComboBox effort = Within<ComboBox>(screen, "SendOptionsPanel", "SendOptionsEffort");
            string[] offered = [((Choice<string?>)model.SelectedItem!).Name, ((Choice<string?>)effort.SelectedItem!).Name];
            TextBlock note = Within<TextBlock>(screen, "SendOptionsPanel", "SendOptionsRunNote");
            List<bool> enabled = [model.IsEffectivelyEnabled, effort.IsEffectivelyEnabled, note.IsEffectivelyVisible];
            RunPickerViewModel run = screen.Model.Active.SendOptions.Run;
            run.SelectedModel = run.Models.Single(choice => choice.Value == "opus");
            screen.Settle();
            ComboBox version = Within<ComboBox>(screen, "SendOptionsPanel", "SendOptionsVersion");
            string[] problems = screen.Misplaced(screen.Named<Border>("SendOptionsCard"));
            Assert.Equal((true, "Latest (5.6)"), (version.IsEffectivelyVisible, ((Choice<string?>)version.SelectedItem!).Name));
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = id, Working = true });
            screen.Settle();
            enabled.AddRange([model.IsEffectivelyEnabled, effort.IsEffectivelyEnabled, note.IsEffectivelyVisible]);
            screen.Model.Active.SendOptions.CancelCommand.Execute(null);
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = id, Message = new ChatMessage { Role = MessageRole.User, Text = "look\nRun with model: opus\nRun with version: 5.5\nRun with effort: xhigh", Time = DateTimeOffset.UtcNow } });
            screen.Settle();
            string shown = screen.Named<TextBlock>("MessageRun").Text!;
            return (offered, enabled.ToArray(), problems, shown);
        });

        Assert.Equal(["Default", "Default"], offered);
        Assert.Equal([true, true, false, false, false, true], enabled);
        Assert.Empty(problems);
        Assert.Equal("Opus 5.5, Extra High effort", shown);
    }

    [Fact]
    public async Task HomeView_SendOptionsOffersARepeatACommitAfterEachRunAlsoStartingAsDontCommitWheneverItOpens()
    {
        Repository();

        (string[] first, string[] chosen, string[] again, int switches, string[] once) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 1200);
            screen.Model.Active!.Chat.Input = "go";
            SendOptionsViewModel options = screen.Model.Active.SendOptions;

            void OpenPanel()
            {
                screen.Model.Active!.OpenSendOptionsCommand.Execute(null);
                screen.Settle();
                options.IsRepeat = true;
                screen.Settle();
            }

            string[] Done() => [.. screen.Named<Grid>("SendOptionsPanel").GetVisualDescendants().OfType<RadioButton>().Where(radio => radio.IsEffectivelyVisible && radio.GroupName == "SendDone").Select(radio => $"{radio.Content}{(radio.IsChecked == true ? "*" : string.Empty)}")];

            OpenPanel();
            string[] first = Done();
            options.IsQueue = true;
            options.IsOnce = true;
            screen.Settle();
            string[] once = Done();
            options.IsRepeat = true;
            screen.Settle();
            screen.Named<Grid>("SendOptionsPanel").GetVisualDescendants().OfType<RadioButton>().Single(radio => Equals(radio.Content, "Commit Each Round")).IsChecked = true;
            screen.Settle();
            string[] chosen = Done();
            int switches = screen.Named<Grid>("SendOptionsPanel").GetVisualDescendants().OfType<ToggleSwitch>().Count(item => item.IsEffectivelyVisible);
            options.CancelCommand.Execute(null);
            OpenPanel();
            return (first, chosen, Done(), switches, once);
        });

        Assert.Equal(["Commit*", "Don't Commit"], once);
        Assert.Equal(["Commit", "Commit Each Round", "Don't Commit*"], first);
        Assert.Equal(["Commit", "Commit Each Round*", "Don't Commit"], chosen);
        Assert.Equal(first, again);
        Assert.Equal(0, switches);
    }

    [Fact]
    public async Task HomeView_ChatErrorShowsWhenItHappenedAboveItsTextAndGoesWithTheNextInputOfAnyClient()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        DateTimeOffset happened = DateTimeOffset.UtcNow.AddMinutes(-3);

        (string[] shown, string[] after) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 900, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(100);
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.Failed, WorkspaceId = workspace.Id, Error = "usage limit reached", Time = happened });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            string[] Texts() => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && block.Text is { Length: > 0 }).Select(block => block.Text!)];
            string[] with = Texts();
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = workspace.Id, Message = new ChatMessage { Role = MessageRole.User, Text = "again", Time = DateTimeOffset.UtcNow } });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            string[] without = Texts();
            window.Close();
            return (with, without);
        });

        int error = Array.IndexOf(shown, "usage limit reached");
        Assert.True(error > 0);
        Assert.Equal(happened.ToStamp(DateTimeOffset.UtcNow), shown[error - 1]);
        Assert.DoesNotContain("usage limit reached", after);
        Assert.DoesNotContain(happened.ToStamp(DateTimeOffset.UtcNow), after.Where(text => text != "again"));
    }

    [Fact]
    public async Task HomeView_ShowsTheUpdateButtonNextToTheWorkspacesButtonOnlyWhenAnUpdateIsAvailableAndConfirmsBeforeUpdating()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [] });
        connection.SetupGet(x => x.ServerVersion).Returns("1.0.0");
        Mock<IAppInfo> info = new();
        info.SetupGet(x => x.Version).Returns("1.0.0");
        Mock<IReleaseFeed> feed = new();
        feed.Setup(x => x.Latest(It.IsAny<CancellationToken>())).ReturnsAsync(new ReleaseInfo { Version = new AppVersion { Major = 1, Minor = 1, Patch = 0 }, Assets = [] });

        (bool hiddenWithout, bool hiddenBefore, bool shown, bool besideMenu, bool dialogBefore, bool dialogAfter, string[] texts, bool drawerButton) = await fixture.Run(() =>
        {
            bool drawerButton;
            HomeViewModel plain = new(connection.Object);
            HomeView plainView = new() { DataContext = plain };
            Window plainWindow = new() { Width = 900, Height = 900, Content = plainView };
            plainWindow.Show();
            bool hiddenWithout = !plainWindow.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible && ToolTip.GetTip(button)?.ToString() == "Update available");
            plainWindow.Close();

            UpdateViewModel update = new(info.Object, connection.Object, feed.Object, null);
            HomeViewModel model = new(connection.Object, ClientLayout.Panels, null, null, null, null, null, null, null, update);
            model.IsDrawerOpen = false;
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            bool hiddenBefore = !window.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible && ToolTip.GetTip(button)?.ToString() == "Update available");
            update.Check().GetAwaiter().GetResult();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Button menu = window.GetVisualDescendants().OfType<Button>().First(button => button.Content?.ToString() == "\u2630");
            Button updating = window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && ToolTip.GetTip(button)?.ToString() == "Update available");
            bool shown = updating.IsEffectivelyVisible && updating.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single().Stroke is Avalonia.Media.ISolidColorBrush stroke && stroke.Color == Avalonia.Media.Color.Parse("#CCCCCC");
            Avalonia.Point menuPoint = Avalonia.VisualExtensions.TranslatePoint(menu, new Avalonia.Point(0, 0), window)!.Value;
            Avalonia.Point updatePoint = Avalonia.VisualExtensions.TranslatePoint(updating, new Avalonia.Point(0, 0), window)!.Value;
            bool besideMenu = updatePoint.X > menuPoint.X && updatePoint.X - menuPoint.X < 120 && Math.Abs(updatePoint.Y - menuPoint.Y) < 20;
            bool dialogBefore = window.GetVisualDescendants().OfType<UpdateDialogView>().Any(dialog => dialog.IsEffectivelyVisible);
            model.IsDrawerOpen = true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            drawerButton = window.GetVisualDescendants().OfType<Button>().Count(button => button.IsEffectivelyVisible && ToolTip.GetTip(button)?.ToString() == "Update available") == 1;
            model.IsDrawerOpen = false;
            updating.Command!.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            UpdateDialogView dialog = window.GetVisualDescendants().OfType<UpdateDialogView>().Single();
            bool dialogAfter = dialog.IsEffectivelyVisible;
            string[] texts = [.. dialog.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty), .. dialog.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Content?.ToString() ?? string.Empty)];
            window.Close();
            return (hiddenWithout, hiddenBefore, shown, besideMenu, dialogBefore, dialogAfter, texts, drawerButton);
        });

        Assert.True(hiddenWithout);
        Assert.True(hiddenBefore);
        Assert.True(shown);
        Assert.True(besideMenu);
        Assert.True(drawerButton);
        Assert.False(dialogBefore);
        Assert.True(dialogAfter);
        Assert.Contains("Update Auto Remote?", texts);
        Assert.Contains("Update", texts);
        Assert.Contains("Cancel", texts);
        connection.Verify(x => x.UpdateServer(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdatingView_ShowsTheStatusTheProgressAndCloseOnlyWhenTheScreenMayBeLeft()
    {
        connection.SetupGet(x => x.ServerVersion).Returns("1.0.0");
        Mock<IAppInfo> info = new();
        info.SetupGet(x => x.Version).Returns("1.0.0");
        Mock<IReleaseFeed> feed = new();
        feed.Setup(x => x.Latest(It.IsAny<CancellationToken>())).ReturnsAsync(new ReleaseInfo { Version = new AppVersion { Major = 1, Minor = 1, Patch = 0 }, Assets = [] });
        TaskCompletionSource gate = new();
        connection.Setup(x => x.UpdateServer(It.IsAny<CancellationToken>())).Returns(gate.Task);

        (string[] running, bool closeWhileRunning, bool closeWhenWaiting) = await fixture.Run(() =>
        {
            UpdateViewModel update = new(info.Object, connection.Object, feed.Object, null);
            update.Check().GetAwaiter().GetResult();
            update.Begin();
            update.ConfirmCommand.Execute(null);
            UpdatingView view = new() { DataContext = update };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            string[] running = [.. window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty)];
            bool closeWhileRunning = window.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible && button.Content?.ToString() == "Close");
            gate.SetResult();
            for (int attempt = 0; attempt < 100 && update.Phase != UpdatePhase.Waiting; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool closeWhenWaiting = window.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible && button.Content?.ToString() == "Close");
            window.Close();
            return (running, closeWhileRunning, closeWhenWaiting);
        });

        Assert.Contains("Updating the server", running);
        Assert.False(closeWhileRunning);
        Assert.True(closeWhenWaiting);
    }

    [Fact]
    public async Task VersionMismatchView_OffersUpdateWhenOneExistsAndAlwaysChangeServer()
    {
        connection.SetupGet(x => x.ServerVersion).Returns("1.2.0");
        Mock<IAppInfo> info = new();
        info.SetupGet(x => x.Version).Returns("1.0.0");
        Mock<IReleaseFeed> feed = new();
        feed.Setup(x => x.Latest(It.IsAny<CancellationToken>())).ReturnsAsync((ReleaseInfo?)null);

        (string[] before, string[] after) = await fixture.Run(() =>
        {
            UpdateViewModel update = new(info.Object, connection.Object, feed.Object, null);
            VersionMismatchViewModel model = new(info.Object, connection.Object, update);
            VersionMismatchView view = new() { DataContext = model };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            string[] Buttons() => [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Content?.ToString() ?? string.Empty)];
            update.Check().GetAwaiter().GetResult();
            string[] before = Buttons();
            feed.Setup(x => x.Latest(It.IsAny<CancellationToken>())).ReturnsAsync(new ReleaseInfo { Version = new AppVersion { Major = 1, Minor = 3, Patch = 0 }, Assets = [] });
            update.Check().GetAwaiter().GetResult();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            string[] after = Buttons();
            window.Close();
            return (before, after);
        });

        Assert.Equal(["Change Server"], before);
        Assert.Equal(["Update", "Change Server"], after);
    }

    [Fact]
    public async Task HomeView_SidebarHasAGearThatOpensTheEnvironmentSettings()
    {
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [] });

        (bool found, bool raised) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            bool raised = false;
            model.EnvironmentRequested += () => raised = true;
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            Button gear = window.GetVisualDescendants().OfType<Button>().Single(button => button.Content?.ToString() == "\u2699\uFE0E" && ToolTip.GetTip(button)?.ToString() == "AI environment settings");
            gear.Command!.Execute(null);
            window.Close();
            return (gear is not null, raised);
        });

        Assert.True(found);
        Assert.True(raised);
    }

    [Fact]
    public async Task HomeView_SettingsHaveAMoveWorkspaceToFolderButtonThatAsksToMoveTheSelectedWorkspace()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());

        (bool visible, WorkspaceInfo? requested) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            WorkspaceInfo? requested = null;
            model.MoveWorkspaceRequested += asked => requested = asked;
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            model.Active!.ToggleSettingsCommand.Execute(null);
            Expand(window);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Button move = window.GetVisualDescendants().OfType<Button>().Single(button => button.Content?.ToString() == "Move Workspace to Folder");
            bool visible = move.IsEffectivelyVisible;
            move.Command!.Execute(null);
            window.Close();
            return (visible, requested);
        });

        Assert.True(visible);
        Assert.Equal(workspace, requested);
    }

    [Fact]
    public async Task MoveWorkspaceView_ShowsWhatMovesAndABrowserForTheTarget()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListFolders("/work", It.IsAny<CancellationToken>())).ReturnsAsync(new FolderListing { Path = "/work", Parent = "/", Folders = [new FolderEntry { Name = "other", Path = "/work/other" }] });

        (bool described, bool button) = await fixture.Run(() =>
        {
            MoveWorkspaceViewModel model = new(connection.Object, workspace);
            model.Open().GetAwaiter().GetResult();
            MoveWorkspaceView view = new() { DataContext = model };
            Window window = new() { Width = 600, Height = 900, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool described = window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text?.Contains("'app'") == true);
            bool button = window.GetVisualDescendants().OfType<Button>().Any(item => item.Content?.ToString() == "Use This Folder");
            window.Close();
            return (described, button);
        });

        Assert.True(described);
        Assert.True(button);
    }

    [Fact]
    public async Task NewWorkspaceView_OffersTheProvidersAndAKeyFieldForTheOnesThatTakeOne()
    {
        (int providers, int keyFieldsClaude, int keyFieldsLocal) = await fixture.Run(() =>
        {
            NewWorkspaceViewModel model = new(connection.Object);
            NewWorkspaceView view = new() { DataContext = model };
            Window window = new() { Width = 600, Height = 900, Content = view };
            window.Show();
            int providers = window.GetVisualDescendants().OfType<ComboBox>().First().ItemCount;
            TextBox[] Keys() => [.. window.GetVisualDescendants().OfType<TextBox>().Where(box => box.PasswordChar != default && box.IsEffectivelyVisible)];
            int claude = Keys().Length;
            model.Provider.SelectedService = model.Provider.Services.Single(choice => choice.Service == AiService.Local);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            int local = Keys().Length;
            window.Close();
            return (providers, claude, local);
        });

        Assert.Equal(4, providers);
        Assert.Equal((1, 0), (keyFieldsClaude, keyFieldsLocal));
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1000)]
    public async Task EnvironmentView_ShowsTheAccountOfAProviderWithItsSignIn(int width)
    {
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment { Accounts = [new ProviderAccount { Service = AiService.Copilot, Id = "work", Name = "Work" }] });
        connection.Setup(x => x.Provider(RemoteCommand.GetProviderStatus, It.IsAny<AiService>(), It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((RemoteCommand _, AiService service, string account, string? _, CancellationToken _) => new ProviderStatus
            {
                Service = service,
                Account = account,
                IsInstalled = true,
                IsSignedIn = false,
                SignIn = new SignInStep { Address = "https://example.com/sign-in", Code = "ABCD-1234", NeedsCode = true, State = SignInState.Waiting }
            });

        (string[] shown, string? code, int accounts, string[] outside) = await fixture.Run(() =>
        {
            EnvironmentViewModel model = new(connection.Object);
            model.Load().GetAwaiter().GetResult();
            Window window = new() { Width = width, Height = 2400, Content = new EnvironmentView { DataContext = model } };
            window.Show();
            model.Tabs.Selected = "Providers";
            model.ProviderTabs.Selected = "Copilot";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            ProviderAccountView view = window.GetVisualDescendants().OfType<ProviderAccountView>().Single(item => item.IsEffectivelyVisible);
            Control[] controls = [.. view.GetVisualDescendants().OfType<Control>().Where(item => item.IsEffectivelyVisible && item is Avalonia.Controls.Button or ComboBox or TextBox)];
            string[] shown = [.. controls.Select(item => item.Name).OfType<string>().Where(name => name.Length > 0 && !name.StartsWith("PART_", StringComparison.Ordinal))];
            string? code = view.GetVisualDescendants().OfType<SelectableTextBlock>().Single(item => item.Name == "SignInCodeText").Text;
            int accounts = view.GetVisualDescendants().OfType<ComboBox>().Single(item => item.Name == "AccountBox").ItemCount;
            string[] outside = [.. controls.Where(item => Avalonia.VisualExtensions.TranslatePoint(item, new Avalonia.Point(item.Bounds.Width, 0), window) is { } end && end.X > width + 1).Select(item => item.Name ?? item.GetType().Name)];
            model.CopilotAccount.Dispose();
            window.Close();
            return (shown, code, accounts, outside);
        });

        Assert.Contains("AccountBox", shown);
        Assert.Contains("AddAccountButton", shown);
        Assert.Contains("EnteredCodeBox", shown);
        Assert.DoesNotContain("SignInButton", shown);
        Assert.DoesNotContain("InstallButton", shown);
        Assert.Equal("ABCD-1234", code);
        Assert.Equal(2, accounts);
        Assert.Empty(outside);
    }

    [Theory]
    [InlineData(360, "NewFolder", "NameBox", "Create In", "Create Workspace")]
    [InlineData(360, "ExistingFolder", "", "Folder", "Create Workspace")]
    [InlineData(360, "Repository", "UrlBox,NameBox,AddFolderButton", "Clone Into", "Clone Repository")]
    [InlineData(1200, "Repository", "UrlBox,NameBox,AddFolderButton", "Clone Into", "Clone Repository")]
    public async Task NewWorkspaceView_ShowsWhatTheChosenSourceNeedsWithTheButtonAlwaysInSight(int width, string source, string shown, string location, string submit)
    {
        connection.Setup(x => x.ListFolders(null, It.IsAny<CancellationToken>())).ReturnsAsync(new FolderListing { Path = "/work", Parent = "/", Folders = [new FolderEntry { Name = "code", Path = "/work/code" }] });

        (string[] visible, string? label, string content, bool inSight) = await fixture.Run(() =>
        {
            NewWorkspaceViewModel model = new(connection.Object);
            model.Open().GetAwaiter().GetResult();
            NewWorkspaceView view = new() { DataContext = model };
            Window window = new() { Width = width, Height = 600, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(item => item.Name == name);
            Named<TouchButton>($"{source}Source").Command!.Execute(source);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.All(window.GetVisualDescendants().OfType<ComboBox>(), box => Assert.NotNull(box.SelectedItem));
            string[] visible = [.. new[] { "UrlBox", "NameBox", "AddFolderButton" }.Where(name => window.GetVisualDescendants().OfType<Control>().Single(item => item.Name == name).IsEffectivelyVisible)];
            TouchButton button = Named<TouchButton>("SubmitButton");
            Avalonia.Point at = Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(), window)!.Value;
            bool inSight = button.IsEffectivelyVisible && at.X >= 0 && at.Y >= 0 && at.X + button.Bounds.Width <= width && at.Y + button.Bounds.Height <= 600;
            (string[], string?, string, bool) result = (visible, Named<TextBlock>("LocationLabel").Text, $"{button.Content}", inSight);
            window.Close();
            return result;
        });

        Assert.Equal(shown.Split(',', StringSplitOptions.RemoveEmptyEntries), visible);
        Assert.Equal((location, submit), (label, content));
        Assert.True(inSight);
    }

    [Fact]
    public async Task EnvironmentView_ShowsTheProviderFieldsAndTheImageFieldsOfTheChosenService()
    {
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment { HasClaudeApiKey = true, ImageGeneration = ImageGenerationKind.None });

        (int refreshButtons, int refreshWithLocal, int rowBoxes, int clearBoxes, int switchesAndDefaults, bool defaultsShown) = await fixture.Run(() =>
        {
            EnvironmentViewModel model = new(connection.Object);
            model.Load().GetAwaiter().GetResult();
            EnvironmentView view = new() { DataContext = model };
            Window window = new() { Width = 700, Height = 1400, Content = view };
            window.Show();
            Expand(window);
            int Refresh() => window.GetVisualDescendants().OfType<Button>().Count(button => button.IsEffectivelyVisible && button.Content?.ToString() is "Refresh Models" or "Refresh Checkpoints");
            int refreshButtons = Refresh();
            model.SelectedImage = model.ImageKinds.Single(choice => choice.Value == ImageGenerationKind.Local);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            int refreshWithLocal = Refresh();
            int rowBoxes = window.GetVisualDescendants().OfType<ComboBox>().Count(box => box.IsEditable && box.IsEffectivelyVisible);
            int clearBoxes = window.GetVisualDescendants().OfType<CheckBox>().Count(box => box.IsEffectivelyVisible && Equals(box.Content, "A key is set, remove it"));
            int switchesAndDefaults = window.GetVisualDescendants().OfType<CheckBox>().Count(item => item.IsEffectivelyVisible && !Equals(item.Content, "A key is set, remove it"));
            bool defaultsShown = window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "New workspaces") && window.GetVisualDescendants().OfType<TextBox>().Any(box => box.IsEffectivelyVisible && box.PlaceholderText == "Standing instructions for the AI...");
            window.Close();
            return (refreshButtons, refreshWithLocal, rowBoxes, clearBoxes, switchesAndDefaults, defaultsShown);
        });

        Assert.Equal(1, refreshButtons);
        Assert.Equal(2, refreshWithLocal);
        Assert.Equal(6, switchesAndDefaults);
        Assert.True(defaultsShown);
        Assert.Equal(3, rowBoxes);
        Assert.Equal(1, clearBoxes);
    }

    [Fact]
    public async Task HomeView_BuildsOnlyTheViewOfEachMessageKindLoadsOlderChunksOnlyWhenTheUserScrollsUpAndDropsThemWhenTheEndIsReachedAgain()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", ShowWork = true };
        string tall = string.Join("\n\n", Enumerable.Range(0, 24).Select(line => $"Paragraph {line} of a long answer that wraps over a few lines when the chat is narrow enough."));
        List<ChatMessage> Chunk(int begin, int end) => [.. Enumerable.Range(begin, end - begin).Select(number => number % 3 == 0 ? new ChatMessage { Role = MessageRole.User, Text = $"u{number}" } : number % 3 == 1 ? new ChatMessage { Role = MessageRole.Assistant, Text = $"w{number}", IsWork = true } : new ChatMessage { Role = MessageRole.Assistant, Text = $"a{number}\n\n{tall}" })];
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), null, It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { ShowWork = true, Messages = Chunk(80, 100), Older = "80" });
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), "80", It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { ShowWork = true, Messages = Chunk(60, 80), Older = "60" });

        int kept = 0;
        int weight = 0;

        foreach (ChatMessage message in Chunk(60, 100).AsEnumerable().Reverse())
        {
            if (kept > 0 && weight + message.Text.Length > 20_000)
            {
                break;
            }

            weight += message.Text.Length;
            kept++;
        }

        (int markdown, int answers, int loadedBefore, int afterScrollUp, int afterEnd) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 700, Content = view };
            window.Show();

            void Settle(Func<bool> done)
            {
                for (int attempt = 0; attempt < 200 && !done(); attempt++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Thread.Sleep(10);
                }

                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }

            ChatViewModel chat = model.Active!.Chat;
            Settle(() => chat.Messages.Count == 20);
            ScrollViewer scroller = window.GetVisualDescendants().OfType<ScrollViewer>().Single(item => item.Name == "MessageScroller");
            Settle(() => scroller.Extent.Height > scroller.Viewport.Height * 2 && scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 1);
            int markdown = window.GetVisualDescendants().OfType<MarkdownView>().Count();
            int answers = chat.Messages.Count(message => message is { Role: MessageRole.Assistant, IsWork: false });
            int loadedBefore = chat.Messages.Count;

            scroller.Offset = new Avalonia.Vector(0, 0);
            Settle(() => chat.Messages.Count == 40);
            int afterScrollUp = chat.Messages.Count;

            scroller.ScrollToEnd();
            Settle(() => chat.Messages.Count == kept);
            int afterEnd = chat.Messages.Count;
            window.Close();
            return (markdown, answers, loadedBefore, afterScrollUp, afterEnd);
        });

        Assert.Equal(answers, markdown);
        Assert.InRange(kept, 21, 39);
        Assert.Equal((20, 40, kept), (loadedBefore, afterScrollUp, afterEnd));
        connection.Verify(x => x.GetHistory(It.IsAny<Guid>(), "80", It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HomeView_StoredInputsIsTheFirstButtonBesideTheMessageBoxAndShowsHowManyAreQueuedAndNothingOfDrafts()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        SavedInput saved = new() { Id = Guid.NewGuid(), Text = "later", Time = DateTimeOffset.UtcNow };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        SavedInput queued = saved with { Id = Guid.NewGuid(), IsQueued = true };

        (bool first, string[] looks) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 800, Content = view };
            window.Show();

            for (int attempt = 0; attempt < 100 && model.Active is null; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            TouchButton stored = window.GetVisualDescendants().OfType<TouchButton>().Single(button => button.Name == "StoredInputsButton");
            bool first = ((WrapPanel)stored.Parent!).Children[0] == stored;
            // Everything of the button that could tell one state from another.
            string Look()
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Avalonia.Controls.Presenters.ContentPresenter frame = stored.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First();
                Border badge = stored.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "QueuedBadge");
                Avalonia.Controls.Shapes.Path glyph = stored.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
                string count = badge.IsEffectivelyVisible ? badge.GetVisualDescendants().OfType<TextBlock>().Single().Text! : "no badge";
                return $"{ToolTip.GetTip(stored)}|{string.Join(' ', stored.Classes.Where(name => !name.StartsWith(':')).Order())}|{frame.Background}|{frame.BorderBrush}|{frame.BorderThickness}|{glyph.Stroke}|{count}";
            }

            void Tell(params SavedInput[] inputs) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.SavedInputsChanged, WorkspaceId = workspace.Id, SavedInputs = inputs });
            List<string> looks = [Look()];
            Tell(saved);
            looks.Add(Look());
            Tell(queued, saved);
            looks.Add(Look());
            Tell(queued);
            looks.Add(Look());
            Tell();
            looks.Add(Look());
            window.Close();
            return (first, looks.ToArray());
        });

        Assert.True(first);
        // Drafts change nothing of it, and only what is queued shows, as its number.
        Assert.StartsWith("Stored Inputs|action|", looks[0]);
        Assert.EndsWith("|no badge", looks[0]);
        Assert.Equal(looks[0], looks[1]);
        Assert.StartsWith("Stored Inputs: 1 queued|action|", looks[2]);
        Assert.EndsWith("|1", looks[2]);
        Assert.Equal(looks[2], looks[3]);
        Assert.Equal(looks[0], looks[4]);
    }

    [Fact]
    public async Task HomeView_ShowsAnAutomaticUsageLimitPauseInTheStatusLineAndAnIconInTheHeaderUntilItEnds()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        LimitPause pause = new() { Window = "5h", PercentUsed = 96, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow.AddMinutes(15) };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        (bool bannerBefore, bool iconBefore, bool bannerShown, string text, bool iconShown, string tip, bool bannerAfter, bool iconAfter) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 800, Content = view };
            window.Show();

            for (int attempt = 0; attempt < 100 && model.Active is null; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Border banner = window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "StatusLine");
            TouchButton icon = window.GetVisualDescendants().OfType<TouchButton>().Single(button => button.Name == "LimitPauseIndicatorButton");
            bool bannerBefore = banner.IsEffectivelyVisible;
            bool iconBefore = icon.IsEffectivelyVisible;
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LimitPauseChanged, WorkspaceId = workspace.Id, LimitPause = pause });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool bannerShown = banner.IsEffectivelyVisible;
            string text = banner.GetVisualDescendants().OfType<TextBlock>().First().Text ?? string.Empty;
            bool iconShown = icon.IsEffectivelyVisible;
            string tip = $"{ToolTip.GetTip(icon)}";
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LimitPauseChanged, WorkspaceId = workspace.Id, LimitPause = null });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool bannerAfter = banner.IsEffectivelyVisible;
            bool iconAfter = icon.IsEffectivelyVisible;
            window.Close();
            return (bannerBefore, iconBefore, bannerShown, text, iconShown, tip, bannerAfter, iconAfter);
        });

        Assert.False(bannerBefore);
        Assert.False(iconBefore);
        Assert.True(bannerShown);
        Assert.Equal("Paused at the usage limit", text);
        Assert.True(iconShown);
        Assert.Contains("Paused automatically", tip);
        Assert.Contains("5h usage window is at 96%", tip);
        Assert.False(bannerAfter);
        Assert.False(iconAfter);
    }

    [Fact]
    public async Task HomeView_AsksBeforeStartingWorkOverTheLimitAndHasAControlThatCancelsTheAutomaticResume()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        LimitPause pause = new() { Window = "5h", PercentUsed = 96, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow.AddMinutes(15) };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [], LimitPause = pause });
        connection.Setup(x => x.Prompt(workspace.Id, "go on", It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("over", pause));
        connection.Setup(x => x.PromptOverLimit(workspace.Id, "go on", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        connection.Setup(x => x.CancelLimitPause(workspace.Id, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        (bool hiddenBefore, string[] buttons, bool shown, string text, bool hiddenAfter, int sentAnyway, int cancelled) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 800, Content = view };
            window.Show();

            void Settle(Func<bool> done)
            {
                for (int attempt = 0; attempt < 200 && !done(); attempt++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(10);
                }

                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }

            Settle(() => model.Active?.Chat.HasLimitPause == true);
            Border overlay = window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "OverLimitOverlay");
            Border banner = window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "StatusLine");
            bool hiddenBefore = !overlay.IsEffectivelyVisible;
            string[] buttons = [.. banner.GetVisualDescendants().OfType<TouchButton>().Where(button => button.IsEffectivelyVisible && button.Content is string).Select(button => $"{button.Content}")];

            model.Active!.Chat.Input = "go on";
            model.Active.Chat.SendCommand.Execute(null);
            Settle(() => model.Active.Chat.IsAskingOverLimit);
            bool shown = overlay.IsEffectivelyVisible;
            string text = string.Join(" | ", overlay.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text));

            overlay.GetVisualDescendants().OfType<TouchButton>().Single(button => $"{button.Content}" == "Start Anyway").Command!.Execute(null);
            Settle(() => !model.Active.Chat.IsAskingOverLimit && model.Active.Chat.Input.Length == 0);
            bool hiddenAfter = !overlay.IsEffectivelyVisible;
            banner.GetVisualDescendants().OfType<TouchButton>().Single(button => button.Name == "CancelAutoResumeButton").Command!.Execute(null);
            Settle(() => model.Active.Chat.Notice is not null);
            window.Close();
            return (hiddenBefore, buttons, shown, text, hiddenAfter, connection.Invocations.Count(call => call.Method.Name == nameof(IServerConnection.PromptOverLimit)), connection.Invocations.Count(call => call.Method.Name == nameof(IServerConnection.CancelLimitPause)));
        });

        Assert.True(hiddenBefore);
        Assert.Equal(["Cancel Auto Resume"], buttons);
        Assert.True(shown);
        Assert.Contains("Over the usage limit", text);
        Assert.Contains("5h usage window is at 96%", text);
        Assert.Contains("Queue", text.Split(" | "));
        Assert.True(hiddenAfter);
        Assert.Equal((1, 1), (sentAnyway, cancelled));
    }

    public enum DuringTheLoad
    {
        Nothing,
        TheUserScrollsOn,
        AMessageArrivesAtTheBottom,
        TheTextOfTheOldMessagesReflows,
    }

    [Theory]
    [InlineData(DuringTheLoad.Nothing, false)]
    [InlineData(DuringTheLoad.TheUserScrollsOn, false)]
    [InlineData(DuringTheLoad.AMessageArrivesAtTheBottom, false)]
    [InlineData(DuringTheLoad.TheTextOfTheOldMessagesReflows, false)]
    [InlineData(DuringTheLoad.Nothing, true)]
    public async Task HomeView_KeepsWhatIsOnScreenWhereItIsWhileOlderChunksLoadWhateverElseHappensMeanwhile(DuringTheLoad during, bool autoScroll)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        string tall = string.Join("\n\n", Enumerable.Range(0, 8).Select(line => $"Paragraph {line} of a long answer that wraps over a few lines when the chat is narrow enough."));
        List<ChatMessage> Chunk(int begin, int end) => [.. Enumerable.Range(begin, end - begin).Select(number => number % 2 == 0 ? new ChatMessage { Role = MessageRole.Assistant, Text = $"a{number}\n\n{tall}" } : new ChatMessage { Role = MessageRole.User, Text = $"u{number}" })];
        TaskCompletionSource<ChatHistory> pending = new();
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), null, It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = Chunk(80, 100), Older = "80" });
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), "80", It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).Returns(pending.Task);

        double moved = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 700, Content = view };
            window.Show();

            void Settle(Func<bool> done)
            {
                for (int attempt = 0; attempt < 200 && !done(); attempt++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Thread.Sleep(10);
                }

                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            ChatViewModel chat = model.Active!.Chat;
            Settle(() => chat.Messages.Count == 20);
            chat.AutoScroll = autoScroll;
            ScrollViewer scroller = window.GetVisualDescendants().OfType<ScrollViewer>().Single(item => item.Name == "MessageScroller");
            Settle(() => scroller.Extent.Height > scroller.Viewport.Height * 2 && scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 1);
            Control OnScreen(string start) => window.GetVisualDescendants().OfType<Control>().First(control => control.DataContext is ChatMessage message && message.Text.StartsWith(start, StringComparison.Ordinal));
            double Y(string start) => Avalonia.VisualExtensions.TranslatePoint(OnScreen(start), new Avalonia.Point(0, 0), scroller)!.Value.Y;

            scroller.Offset = new Avalonia.Vector(0, 300);
            Settle(() => false || scroller.Offset.Y == 300);
            scroller.Offset = new Avalonia.Vector(0, 0);
            Settle(() => false || scroller.Offset.Y == 0);
            Settle(() => chat.HasMore);
            double before = Y("a80");

            if (during == DuringTheLoad.TheUserScrollsOn)
            {
                scroller.Offset = new Avalonia.Vector(0, 25);
                Settle(() => scroller.Offset.Y == 25);
                before = Y("a80");
            }
            else if (during == DuringTheLoad.AMessageArrivesAtTheBottom)
            {
                connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = workspace.Id, Message = new ChatMessage { Role = MessageRole.Assistant, Text = $"live\n\n{tall}" } });
                Settle(() => false || chat.Messages.Count == 21);
                before = Y("a80");
            }

            pending.SetResult(new ChatHistory { Messages = Chunk(60, 80), Older = "60" });
            Settle(() => chat.Messages.Count >= 40 || (autoScroll && chat.Messages.Count >= 20 && chat.Messages[0].Text.StartsWith("a60", StringComparison.Ordinal)));

            for (int round = 0; round < 5; round++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Thread.Sleep(20);
            }

            if (during == DuringTheLoad.TheTextOfTheOldMessagesReflows)
            {
                before = Y("a80");
                window.Width = 1000;
                Settle(() => false || window.Width == 1000);
            }

            double after = Y("a80");
            window.Close();
            return after - before;
        });

        Assert.InRange(moved, -1.5, 1.5);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HomeView_KeepsTheMessageOnScreenInPlaceWhenTheWorkIsTurnedOnOrOffBetweenTheMessages(bool turningOn)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app", ShowWork = !turningOn };
        string tall = string.Join("\n\n", Enumerable.Range(0, 5).Select(line => $"Paragraph {line} of a long answer that wraps over a few lines when the chat is narrow enough."));
        DateTimeOffset stamp = DateTimeOffset.UtcNow;
        List<ChatMessage> Answers() => [.. Enumerable.Range(60, 40).Select(number => new ChatMessage { Role = MessageRole.Assistant, Text = $"a{number}\n\n{tall}", Time = stamp })];
        List<ChatMessage> WithWork() => [.. Answers().SelectMany(answer => new[] { new ChatMessage { Role = MessageRole.Assistant, Text = $"Read {answer.Text[..3]}.txt", IsWork = true, Time = answer.Time }, new ChatMessage { Role = MessageRole.Assistant, Text = "→ 12 lines", IsWork = true, Time = answer.Time }, answer, new ChatMessage { Role = MessageRole.Assistant, Text = $"Run step {answer.Text[..3]}", IsWork = true, Time = answer.Time } })];
        int expected = turningOn ? WithWork().Count : Answers().Count;
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), null, It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = turningOn ? Answers() : WithWork(), ShowWork = !turningOn });

        (double moved, int shown, int firstVisible) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 700, Content = view };
            window.Show();

            void Settle(Func<bool> done)
            {
                for (int attempt = 0; attempt < 300 && !done(); attempt++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Thread.Sleep(10);
                }

                for (int round = 0; round < 5; round++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Thread.Sleep(20);
                }
            }

            ChatViewModel chat = model.Active!.Chat;
            Settle(() => chat.Messages.Count == (turningOn ? Answers().Count : WithWork().Count));
            chat.AutoScroll = false;
            ScrollViewer scroller = window.GetVisualDescendants().OfType<ScrollViewer>().Single(item => item.Name == "MessageScroller");
            Settle(() => scroller.Extent.Height > scroller.Viewport.Height * 2);
            Control OnScreen(string start) => window.GetVisualDescendants().OfType<Control>().First(control => control.DataContext is ChatMessage message && message.Text.StartsWith(start, StringComparison.Ordinal));
            double Y(string start) => Avalonia.VisualExtensions.TranslatePoint(OnScreen(start), new Avalonia.Point(0, 0), scroller)!.Value.Y;

            scroller.Offset = new Avalonia.Vector(0, scroller.Extent.Height / 2);
            Settle(() => false || scroller.Offset.Y > 0);
            Control first = window.GetVisualDescendants().OfType<Control>().First(control => control.DataContext is ChatMessage { IsWork: false } message && message.Text.StartsWith('a') && Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(0, 0), scroller)!.Value.Y + control.Bounds.Height > 0);
            string keep = ((ChatMessage)first.DataContext!).Text[..3];
            double before = Y(keep);

            connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), null, It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = turningOn ? WithWork() : Answers(), ShowWork = turningOn });
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.ShowWorkChanged, WorkspaceId = workspace.Id, ShowWork = turningOn });
            Settle(() => chat.Messages.Count == expected);
            double after = Y(keep);
            window.Close();
            return (after - before, chat.Messages.Count, int.Parse(keep[1..], CultureInfo.InvariantCulture));
        });

        Assert.Equal(expected, shown);
        Assert.InRange(firstVisible, 60, 99);
        Assert.InRange(moved, -1.5, 1.5);
    }

    [Fact]
    public async Task HomeView_KeepsTheMessageAtTheTopOfTheScreenInPlaceThroughSeveralChunksLoadedOneAfterTheOtherWhileTheUserKeepsScrollingUp()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        string tall = string.Join("\n\n", Enumerable.Range(0, 5).Select(line => $"Paragraph {line} of a long answer that wraps over a few lines when the chat is narrow enough."));
        List<ChatMessage> Chunk(int begin, int end) => [.. Enumerable.Range(begin, end - begin).Select(number => new ChatMessage { Role = MessageRole.Assistant, Text = $"a{number}\n\n{tall}" })];
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), null, It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = Chunk(80, 100), Older = "80" });
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.Is<string?>(cursor => cursor != null), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, string? cursor, int? _, int? characters, CancellationToken _) =>
        {
            Thread.Sleep(30);
            int end = int.Parse(cursor!, CultureInfo.InvariantCulture);
            int begin = Math.Max(0, end - 20);
            return new ChatHistory { Messages = Chunk(begin, end), Older = begin > 0 ? begin.ToString(CultureInfo.InvariantCulture) : null };
        });

        double[] moves = await fixture.Run<double[]>(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 700, Content = view };
            window.Show();

            void Pump(int rounds)
            {
                for (int round = 0; round < rounds; round++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Thread.Sleep(20);
                }
            }

            ChatViewModel chat = model.Active!.Chat;
            Pump(20);
            chat.AutoScroll = false;
            ScrollViewer scroller = window.GetVisualDescendants().OfType<ScrollViewer>().Single(item => item.Name == "MessageScroller");
            scroller.ScrollToEnd();
            Pump(10);
            Control OnScreen(string start) => window.GetVisualDescendants().OfType<Control>().First(control => control.DataContext is ChatMessage message && message.Text.StartsWith(start, StringComparison.Ordinal));
            double Y(string start) => Avalonia.VisualExtensions.TranslatePoint(OnScreen(start), new Avalonia.Point(0, 0), scroller)!.Value.Y;
            List<double> moved = [];

            foreach (int first in new[] { 80, 60, 40 })
            {
                scroller.Offset = new Avalonia.Vector(0, 0);
                Pump(3);
                double before = Y($"a{first}");
                int count = chat.Messages.Count;

                for (int wait = 0; wait < 100 && chat.Messages.Count == count; wait++)
                {
                    Pump(1);
                }

                Pump(8);
                moved.Add(Y($"a{first}") - before);
            }

            window.Close();
            return [.. moved];
        });

        Assert.All(moves, move => Assert.InRange(move, -1.5, 1.5));
    }

    // How many paragraphs the long messages of a long chat have.
    private int paragraphs = 5;

    private List<ChatMessage> Numbered(int begin, int end, params int[] inputs)
    {
        string tall = string.Join("\n\n", Enumerable.Range(0, paragraphs).Select(line => $"Paragraph {line} of a long answer that wraps over a few lines when the chat is narrow enough."));
        string rich = "## Heading\n\n- one item\n- another item\n\n```csharp\nint x = 1;\n```\n\n| A | B |\n|---|---|\n| 1 | 2 |\n\n> a quote";
        // The headless stand-in for text never finishes wrapping a blank line in the single block of text an input is, so inputs have none.
        string Body(int number) => inputs.Contains(number) ? "an input\nover two lines" : $"\n{(number % 3 == 0 ? rich : number % 3 == 1 ? tall : "short")}";
        return [.. Enumerable.Range(begin, end - begin).Select(number => new ChatMessage { Role = inputs.Contains(number) ? MessageRole.User : MessageRole.Assistant, Text = $"a{number}\n{Body(number)}", Time = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(number) })];
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HomeView_JumpsBackThroughTheInputsWithEachAtTheTopOfTheChatReadingOlderMessagesAsNeeded(bool autoScroll)
    {
        // The messages from a40 to a79 hold no input, so getting past them takes more than one read.
        (string[] visited, string stayed, string[] fromBetween, bool released, double moved, bool loaded) = await InALongChat((chat, scroller, window, workspace, pump) =>
        {
            chat.AutoScroll = autoScroll;
            ItemsControl list = window.GetVisualDescendants().OfType<ItemsControl>().Single(item => item.Name == "MessageList");
            TouchButton button = window.GetVisualDescendants().OfType<TouchButton>().Single(item => item.Name == "PreviousInputButton");

            Border Entry(string start) => list.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "UserEntry" && border.DataContext is ChatMessage message && message.Text.StartsWith($"{start}\n", StringComparison.Ordinal));
            double Y(Control control) => Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(0, 0), scroller)!.Value.Y;
            string AtTop() => string.Join(",", list.GetVisualDescendants().OfType<Border>().Where(border => border.Name == "UserEntry" && Math.Abs(Y(border)) <= 1.5).Select(border => ((ChatMessage)border.DataContext!).Text.Split('\n')[0]));

            string Press()
            {
                Avalonia.Point at = Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                window.MouseDown(at, Avalonia.Input.MouseButton.Left);
                window.MouseUp(at, Avalonia.Input.MouseButton.Left);
                FinishJump((HomeView)window.Content!, pump);
                return AtTop();
            }

            string[] visited = [.. Enumerable.Range(0, 5).Select(_ => Press())];
            bool released = !chat.AutoScroll;
            bool loaded = !chat.HasMore;
            // There is none before the first.
            string stayed = Press();

            // From between two inputs it goes to the one above, and from inside one to its own top.
            scroller.Offset = new Avalonia.Vector(0, scroller.Offset.Y + Y(Entry("a29")) - 60);
            pump(10);
            string between = Press();
            scroller.Offset = new Avalonia.Vector(0, scroller.Offset.Y + Y(Entry("a29")) + 40);
            pump(10);
            string inside = Press();

            double before = Y(Entry("a29"));
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = workspace.Id, Message = new ChatMessage { Role = MessageRole.Assistant, Text = "new output" } });
            pump(20);

            return (visited, stayed, new[] { between, inside }, released, Y(Entry("a29")) - before, loaded);
        }, 3, 27, 29, 83, 90);

        Assert.Equal(["a90", "a83", "a29", "a27", "a3"], visited);
        Assert.Equal("a3", stayed);
        Assert.Equal(["a27", "a29"], fromBetween);
        Assert.True(released);
        Assert.True(loaded);
        Assert.InRange(moved, -1.5, 1.5);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task HomeView_JumpsFromTheEndToAnInputThatIsManyReadsAwayAlsoWhileOutputArrives(bool autoScroll, bool outputArrives, bool hasInput)
    {
        // Reading back to a3 holds far more text than the window of the newest messages keeps, which is what gets trimmed at the end and as output arrives.
        paragraphs = 25;
        (bool atTop, bool auto, bool atEnd, int reads) = await InALongChat((chat, scroller, window, workspace, pump) =>
        {
            chat.AutoScroll = autoScroll;
            pump(10);
            TouchButton button = window.GetVisualDescendants().OfType<TouchButton>().Single(item => item.Name == "PreviousInputButton");
            Avalonia.Point at = Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            connection.Invocations.Clear();
            window.MouseDown(at, Avalonia.Input.MouseButton.Left);
            window.MouseUp(at, Avalonia.Input.MouseButton.Left);

            for (int round = 0; round < 30; round++)
            {
                if (outputArrives)
                {
                    connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = workspace.Id, Message = new ChatMessage { Role = MessageRole.Assistant, Text = $"new output {round}" } });
                }

                pump(2);
            }

            FinishJump((HomeView)window.Content!, pump);
            bool atTop = window.GetVisualDescendants().OfType<Border>().Any(border => border.Name == "UserEntry" && Math.Abs(Avalonia.VisualExtensions.TranslatePoint(border, new Avalonia.Point(0, 0), scroller)!.Value.Y) <= 1.5);
            return (atTop, chat.AutoScroll, IsAtEnd(scroller), connection.Invocations.Count(call => call.Method.Name == nameof(IServerConnection.GetHistory)));
        }, hasInput ? [3] : []);

        Assert.Equal(hasInput, atTop);
        // Every older message is read once.
        Assert.Equal(4, reads);

        if (hasInput)
        {
            Assert.False(auto);
        }
        else
        {
            // With nowhere to go, the chat is left as it was.
            Assert.Equal((autoScroll, true), (auto, atEnd || outputArrives && !autoScroll));
        }
    }

    [Theory]
    [InlineData(ClientLayout.Panels, 83)]
    [InlineData(ClientLayout.Panels, 3)]
    [InlineData(ClientLayout.Tabs, 29)]
    public async Task Activity_PressingAnEntryShowsTheChatWithTheInputOfItsWorkAtTheTop(ClientLayout layout, int number)
    {
        DateTimeOffset started = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(number).AddSeconds(2);
        ActivityEntry entry = new() { Id = Guid.NewGuid(), StartedAt = started, Source = ActivitySource.Queue, Title = $"a{number}", Text = $"a{number}\nan input\nover two lines" };
        connection.Setup(x => x.GetActivity(It.IsAny<Guid>(), null, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ActivityPage { Entries = [entry] });

        (bool chatShown, string top, bool auto) = await InALongChat((chat, scroller, window, _, pump) =>
        {
            HomeView view = (HomeView)window.Content!;
            WorkspaceViewModel workspace = ((HomeViewModel)view.DataContext!).Active!;
            workspace.ShowActivityCommand.Execute(null);
            pump(20);
            Button row = window.GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("activity") && button.IsEffectivelyVisible);
            row.Command!.Execute(row.CommandParameter);
            FinishJump(view, pump);
            string top = string.Join(",", window.GetVisualDescendants().OfType<Border>().Where(border => border.Name == "UserEntry" && Math.Abs(Avalonia.VisualExtensions.TranslatePoint(border, new Avalonia.Point(0, 0), scroller)!.Value.Y) <= 1.5).Select(border => ((ChatMessage)border.DataContext!).Text.Split('\n')[0]));
            return (workspace.ShowChatView && scroller.IsEffectivelyVisible, top, chat.AutoScroll);
        }, layout, 3, 27, 29, 83, 90);

        Assert.True(chatShown);
        Assert.Equal($"a{number}", top);
        Assert.False(auto);
    }

    // A jump may read older messages several times, which takes as long as the machine is slow; then what it moved is laid out.
    private void FinishJump(HomeView view, Action<int> pump)
    {
        pump(2);

        for (int round = 0; round < 1000 && view.IsJumping; round++)
        {
            pump(1);
        }

        Assert.False(view.IsJumping);
        pump(40);
    }

    // Shows a chat of the messages a80 to a99, with older ones to load twenty at a time after a delay as a server takes, and hands the view to the actions of a test.
    private Task<T> InALongChat<T>(Func<ChatViewModel, ScrollViewer, Window, WorkspaceInfo, Action<int>, T> actions, params int[] inputs) => InALongChat(actions, ClientLayout.Panels, inputs);

    private async Task<T> InALongChat<T>(Func<ChatViewModel, ScrollViewer, Window, WorkspaceInfo, Action<int>, T> actions, ClientLayout layout, params int[] inputs)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), null, It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => new ChatHistory { Messages = Numbered(80, 100, inputs), Older = "80" });
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.Is<string?>(cursor => cursor != null), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).Returns(async (Guid _, string? cursor, int? _, int? _, CancellationToken _) =>
        {
            await Task.Delay(30);
            int end = int.Parse(cursor!, CultureInfo.InvariantCulture);
            int begin = Math.Max(0, end - 20);
            return new ChatHistory { Messages = Numbered(begin, end, inputs), Older = begin > 0 ? begin.ToString(CultureInfo.InvariantCulture) : null };
        });

        return await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, layout);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = layout == ClientLayout.Tabs ? 360 : 1200, Height = 700, Content = view };
            window.Show();

            if (layout == ClientLayout.Tabs)
            {
                // A phone opens with the list of workspaces in front.
                model.IsDrawerOpen = false;
            }

            void Pump(int rounds)
            {
                for (int round = 0; round < rounds; round++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Thread.Sleep(10);
                }
            }

            Pump(30);
            ScrollViewer scroller = window.GetVisualDescendants().OfType<ScrollViewer>().Single(item => item.Name == "MessageScroller");
            T result = actions(model.Active!.Chat, scroller, window, workspace, Pump);
            window.Close();
            return result;
        });
    }

    private bool IsAtEnd(ScrollViewer scroller) => scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 2;

    // The user scrolls up in steps, as with a wheel.
    private void ScrollUp(ScrollViewer scroller, Action<int> pump, int steps)
    {
        for (int step = 0; step < steps; step++)
        {
            scroller.Offset = new Avalonia.Vector(0, Math.Max(0, scroller.Offset.Y - 200));
            pump(5);
        }
    }

    [Fact]
    public async Task HomeView_LetsTheUserScrollUpThroughEveryChunkWithAutoScrollOnWithoutBeingTakenToTheEnd()
    {
        (int times, int shown, bool more, bool auto) = await InALongChat((chat, scroller, window, _, pump) =>
        {
            bool started = IsAtEnd(scroller);
            int taken = started ? 0 : 1;

            for (int step = 0; step < 200 && (chat.HasMore || scroller.Offset.Y > 1); step++)
            {
                ScrollUp(scroller, pump, 1);

                // Text that wraps anew grows the chat without anything new in it.
                if (step % 25 == 12)
                {
                    window.Width = window.Width > 1100 ? 1000 : 1200;
                    pump(8);
                }

                taken += IsAtEnd(scroller) ? 1 : 0;
            }

            return (taken, chat.Messages.Count, chat.HasMore, chat.AutoScroll);
        });

        Assert.Equal((0, 100, false, true), (times, shown, more, auto));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task HomeView_GoesToTheEndForNewOutputOnlyWhileAutoScrollIsOn(bool autoScroll, bool streamed)
    {
        (bool before, bool after) = await InALongChat((chat, scroller, _, workspace, pump) =>
        {
            chat.AutoScroll = autoScroll;

            if (streamed)
            {
                chat.ShowWork = true;
                pump(5);
            }

            ScrollUp(scroller, pump, 30);
            bool left = IsAtEnd(scroller);
            connection.Raise(x => x.EventReceived += null, streamed
                ? new RemoteEvent { Kind = RemoteEventKind.MessageDelta, WorkspaceId = workspace.Id, Text = "a piece of what is being written" }
                : new RemoteEvent { Kind = RemoteEventKind.MessageAdded, WorkspaceId = workspace.Id, Message = new ChatMessage { Role = MessageRole.Assistant, Text = "new output" } });
            pump(20);
            return (left, IsAtEnd(scroller));
        });

        Assert.False(before);
        Assert.Equal(autoScroll, after);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HomeView_StaysPutWhenTheChatIsReadAgainUnlessItHoldsSomethingNew(bool somethingNew)
    {
        (double moved, bool end) = await InALongChat((chat, scroller, window, workspace, pump) =>
        {
            ScrollUp(scroller, pump, 40);
            int count = chat.Messages.Count;
            Control kept = window.GetVisualDescendants().OfType<Control>().First(control => control.DataContext is ChatMessage && control.GetVisualParent() is Panel && Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(0, 0), scroller)!.Value.Y + control.Bounds.Height > 0);
            string name = ((ChatMessage)kept.DataContext!).Text.Split('\n')[0];
            double Y() => Avalonia.VisualExtensions.TranslatePoint(window.GetVisualDescendants().OfType<Control>().First(control => control.DataContext is ChatMessage message && message.Text.Split('\n')[0] == name && control.GetVisualParent() is Panel), new Avalonia.Point(0, 0), scroller)!.Value.Y;
            double before = Y();

            if (somethingNew)
            {
                connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), null, It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [.. Numbered(81, 100), new ChatMessage { Role = MessageRole.Assistant, Text = "written while away" }], Older = "81" });
            }

            // As after a connection that was lost.
            Task read = chat.Resync();

            for (int round = 0; round < 100 && !read.IsCompleted; round++)
            {
                pump(1);
            }

            pump(20);
            return (somethingNew ? 0 : Y() - before, IsAtEnd(scroller));
        });

        Assert.Equal(somethingNew, end);
        Assert.InRange(moved, -1.5, 1.5);
    }

    [Fact]
    public async Task HomeView_ShowsTheLocalTimeUnderEachMessageThatHasOne()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        DateTimeOffset written = DateTimeOffset.UtcNow.AddMinutes(-3);
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory
        {
            Messages =
            [
                new ChatMessage { Role = MessageRole.User, Text = "hello", Time = written },
                new ChatMessage { Role = MessageRole.Assistant, Text = "hi there", Time = written },
                new ChatMessage { Role = MessageRole.Assistant, Text = "no time" }
            ]
        });

        (string[] found, bool userStampOnTheLeft) stamps = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 800, Content = view };
            window.Show();

            for (int attempt = 0; attempt < 100 && model.Active!.Chat.Messages.Count < 3; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            TextBlock[] blocks = [.. window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && block.FontSize == 11 && block.Classes.Contains("muted"))];
            string[] found = [.. blocks.Select(block => block.Text ?? string.Empty)];
            Border bubble = blocks[0].FindAncestorOfType<Border>()!;
            Avalonia.Point stampAt = Avalonia.VisualExtensions.TranslatePoint(blocks[0], new Avalonia.Point(0, 0), bubble)!.Value;
            bool userStampOnTheLeft = blocks[0].HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Left && stampAt.X < 24 && bubble.Bounds.Width - stampAt.X - blocks[0].Bounds.Width > 24;
            window.Close();
            return (found, userStampOnTheLeft);
        });

        string expected = written.ToStamp(DateTimeOffset.UtcNow);
        Assert.Equal([expected, expected], stamps.found);
        Assert.True(stamps.userStampOnTheLeft);
    }

    [Fact]
    public async Task HomeView_ShowsTheNewWindowButtonRightOfTheWorkspacesButtonOnlyWhenTheClientCanOpenWindows()
    {
        Mock<INewWindow> newWindow = new();
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [] });

        (bool without, bool with, bool rightOfMenu, bool opened) = await fixture.Run(() =>
        {
            bool Shown(HomeViewModel model, out double left, out double menu)
            {
                HomeView view = new() { DataContext = model };
                Window window = new() { Width = 900, Height = 600, Content = view };
                window.Show();
                TouchButton? button = window.GetVisualDescendants().OfType<TouchButton>().FirstOrDefault(item => item.IsEffectivelyVisible && ToolTip.GetTip(item)?.ToString() == "Open a new window");
                TouchButton menuButton = window.GetVisualDescendants().OfType<TouchButton>().First(item => item.Content?.ToString() == "\u2630");
                left = button is null ? 0 : Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(), window)!.Value.X;
                menu = Avalonia.VisualExtensions.TranslatePoint(menuButton, new Avalonia.Point(), window)!.Value.X;
                bool visible = button is not null;

                if (button is not null)
                {
                    button.Command?.Execute(null);
                }

                window.Close();
                return visible;
            }

            HomeViewModel plain = new(connection.Object, ClientLayout.Panels);
            plain.Start().GetAwaiter().GetResult();
            HomeViewModel capable = new(connection.Object, ClientLayout.Panels, null, null, null, null, null, null, newWindow.Object);
            capable.Start().GetAwaiter().GetResult();
            bool without = Shown(plain, out _, out _);
            bool with = Shown(capable, out double left, out double menu);
            return (without, with, left > menu, newWindow.Invocations.Count > 0);
        });

        Assert.False(without);
        Assert.True(with);
        Assert.True(rightOfMenu);
        Assert.True(opened);
    }

    [Fact]
    public async Task HomeView_SendsOnShiftEnterAndStartsANewLineOnEnter()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        List<string> sent = [];
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<Guid, string, CancellationToken>((_, text, _) => sent.Add(text)).Returns(Task.CompletedTask);

        (string afterEnter, int sentByEnter, int sentByShiftEnter, string afterShiftEnter) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            TextBox box = window.GetVisualDescendants().OfType<TextBox>().First(item => item.Name == "ChatInput");
            box.Focus();
            model.Active!.Chat.Input = "hello";
            box.CaretIndex = 5;
            window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
            string afterEnter = model.Active.Chat.Input;
            int sentByEnter = sent.Count;
            window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.Shift, Avalonia.Input.PhysicalKey.Enter, null);

            for (int attempt = 0; attempt < 100 && sent.Count == 0; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            string afterShiftEnter = model.Active.Chat.Input;
            window.Close();
            return (afterEnter, sentByEnter, sent.Count, afterShiftEnter);
        });

        Assert.Equal("hello\n", afterEnter.Replace("\r\n", "\n"));
        Assert.Equal((0, 1), (sentByEnter, sentByShiftEnter));
        Assert.Equal(string.Empty, afterShiftEnter);
        Assert.StartsWith("hello", sent[0], StringComparison.Ordinal);
    }

    private readonly SavedPrompt[] offered =
    [
        new() { Id = Guid.NewGuid(), Name = "Review", Prompt = "review it" },
        new() { Id = Guid.NewGuid(), Name = "A saved prompt with a name far too long to fit the width of the list it is shown in", Prompt = "a prompt that goes on and on, long enough to need more than the two lines of it the list shows, so that what is left over is trimmed away at the end of the second line, which this sentence makes sure of" }
    ];

    // Taps the saved prompts button and waits for the list it pops up.
    private TouchButton[] OpenPrompts(Screen screen)
    {
        TouchButton button = screen.Named<TouchButton>("SavedPromptsButton");
        Click(screen.Window, button);
        Control content = (Control)((Flyout)button.Flyout!).Content!;
        TouchButton[] Items() => [.. content.GetVisualDescendants().OfType<TouchButton>().Where(item => item.Classes.Contains("savedPrompt") && item.IsEffectivelyVisible)];
        Wait(() => Items().Length == offered.Length, 5000);
        screen.Settle();
        return Items();
    }

    private bool PromptsAreOpen(Screen screen) => ((Flyout)screen.Named<TouchButton>("SavedPromptsButton").Flyout!).IsOpen;

    // The list may pop up in a window of its own.
    private Window WindowOf(Control control) => TopLevel.GetTopLevel(control) as Window ?? throw new InvalidOperationException($"It is in {TopLevel.GetTopLevel(control)?.GetType().Name ?? "nothing"}.");

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_caretBounds")]
    private static extern ref Avalonia.Rect CaretBounds(Avalonia.Controls.Presenters.TextPresenter presenter);

    [Theory]
    [InlineData(Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.Key.Y)]
    [InlineData(Avalonia.Input.RawInputModifiers.Control | Avalonia.Input.RawInputModifiers.Shift, Avalonia.Input.Key.Z)]
    public async Task HomeView_UndoesAndRedoesTheMessageBoxInWholeChunksOfTyping(Avalonia.Input.RawInputModifiers redoModifiers, Avalonia.Input.Key redoKey)
    {
        Repository();

        (string[] texts, string[] inputs) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 1280, ClientLayout.Panels);
            TextBox box = screen.Named<TextBox>("ChatInput");
            box.Focus();

            foreach (char letter in "hello big world")
            {
                screen.Window.KeyTextInput(letter.ToString());
            }

            screen.Settle();
            void Press(Avalonia.Input.Key key, Avalonia.Input.RawInputModifiers modifiers) => screen.Window.KeyPress(key, modifiers, Avalonia.Input.PhysicalKey.None, null);
            string[] texts = [box.Text ?? string.Empty];
            Press(Avalonia.Input.Key.Z, Avalonia.Input.RawInputModifiers.Control);
            texts = [.. texts, box.Text ?? string.Empty];
            Press(redoKey, redoModifiers);
            texts = [.. texts, box.Text ?? string.Empty];
            return (texts, new[] { screen.Model.Active!.Chat.Input ?? string.Empty });
        });

        Assert.Equal(["hello big world", string.Empty, "hello big world"], texts);
        Assert.Equal(["hello big world"], inputs);
    }

    [Theory]
    [InlineData(360, ClientLayout.Tabs)]
    [InlineData(1280, ClientLayout.Panels)]
    public async Task HomeView_SetsTheLinesEnterStartsInTheMessageBoxApartButNotThoseOfWrapping(int width, ClientLayout layout)
    {
        Repository();
        string wrapping = string.Join(' ', Enumerable.Repeat("wrapping", 40));

        await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, layout);
            TextBox box = screen.Named<TextBox>("ChatInput");
            box.Focus();
            screen.Model.Active!.Chat.Input = $"one\n{wrapping}\nthree\nlast";
            screen.Settle();
            SpacedTextPresenter presenter = box.GetVisualDescendants().OfType<SpacedTextPresenter>().Single();
            IReadOnlyList<Avalonia.Media.TextFormatting.TextLine> lines = presenter.TextLayout.TextLines;
            double plain = lines[^1].Height;
            int[] apart = [0, lines.Count - 3, lines.Count - 2];

            Assert.True(lines.Count > 5, $"only {lines.Count} lines, so nothing wrapped");
            Assert.All(Enumerable.Range(0, lines.Count), index => Assert.Equal(apart.Contains(index) ? plain + 6 : plain, lines[index].Height, 3));
            Assert.Equal(lines.Sum(line => line.Height), presenter.Bounds.Height, 1.0);

            // The caret is as high on every line, and starts where its line does.
            double top = 0;

            for (int index = 0; index < lines.Count; index++)
            {
                box.CaretIndex = lines[index].FirstTextSourceIndex;
                screen.Settle();
                Assert.Equal(top, CaretBounds(presenter).Y, 3);
                Assert.Equal(plain, CaretBounds(presenter).Height, 3);
                top += lines[index].Height;
            }

            // The arrow keys go one line at a time over the space, both ways.
            box.CaretIndex = 0;

            foreach (Avalonia.Input.Key key in new[] { Avalonia.Input.Key.Down, Avalonia.Input.Key.Up })
            {
                int[] visited = [.. Enumerable.Range(1, lines.Count - 1).Select(_ =>
                {
                    screen.Window.KeyPress(key, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
                    screen.Settle();
                    return box.CaretIndex;
                })];
                IEnumerable<int> starts = lines.Select(line => line.FirstTextSourceIndex);
                Assert.Equal(key == Avalonia.Input.Key.Down ? starts.Skip(1) : starts.Reverse().Skip(1), visited);
            }

            // A press lands on the line it is made on, also below the space.
            Avalonia.Media.TextHitTestResult hit = presenter.TextLayout.HitTestPoint(new Avalonia.Point(1, lines[0].Height + 2));
            Assert.Equal(lines[1].FirstTextSourceIndex, hit.TextPosition);
            return true;
        });
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task HomeView_PopsUpTheSavedPromptsWhereTheSendButtonIsWhileNothingIsTypedAndSendsTheOneChosen(int width)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(offered);
        List<string> sent = [];
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<Guid, string, CancellationToken>((_, text, _) => sent.Add(text)).Returns(Task.CompletedTask);

        (bool looks, bool closedFirst, string[] listed, string[] words, string[] problems, string area, bool closedAfter, bool escaped, bool gone) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            TouchButton button = screen.Named<TouchButton>("SavedPromptsButton");
            bool looks = button.IsEffectivelyVisible && button.Classes.Contains("primary") && !button.Classes.Contains("icon") && button.Width == 34 && button.Height == 34 && Equals(ToolTip.GetTip(button), "Saved Prompts. Right-click or hold to combine several") && button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any();
            bool closedFirst = !PromptsAreOpen(screen);

            TouchButton[] items = OpenPrompts(screen);
            string[] listed = [.. items.Select(item => item.GetVisualDescendants().OfType<TextBlock>().First().Text!)];
            Control content = (Control)((Flyout)button.Flyout!).Content!;
            string[] words = [.. content.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text!)];
            string[] problems = screen.Misplaced(content);
            // It stays within the window, also on the narrowest.
            Window popup = WindowOf(content);
            Avalonia.Point corner = Avalonia.VisualExtensions.TranslatePoint(content, new Avalonia.Point(), popup)!.Value;
            string area = corner.X >= 0 && corner.Y >= 0 && corner.X + content.Bounds.Width <= popup.Bounds.Width + 0.5 && corner.Y + content.Bounds.Height <= popup.Bounds.Height + 0.5 ? "within" : $"{corner} {content.Bounds.Size} of {popup.Bounds.Size}";

            Click(popup, items[0]);
            Wait(() => sent.Count > 0);
            screen.Settle();
            bool closedAfter = !PromptsAreOpen(screen) && !screen.Model.Active!.SendOptions.IsOpen;

            OpenPrompts(screen);
            WindowOf(content).KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
            screen.Settle();
            bool escaped = !PromptsAreOpen(screen);

            screen.Model.Active!.Chat.Input = "check the parser";
            screen.Settle();
            return (looks, closedFirst, listed, words, problems, area, closedAfter, escaped, !button.IsEffectivelyVisible);
        });

        Assert.True(looks);
        Assert.True(closedFirst);
        Assert.Equal(offered.Select(prompt => prompt.Name), listed);
        Assert.Equal(["Saved Prompts", .. offered.Select(prompt => prompt.Name)], words);
        Assert.Empty(problems);
        Assert.Equal("within", area);
        Assert.Equal(["review it"], sent);
        Assert.True(closedAfter);
        Assert.True(escaped, "Escape left the list open.");
        Assert.True(gone);
    }

    [Theory]
    [InlineData(false, new[] { "Saved Prompts" })]
    [InlineData(true, new[] { "Saved Prompts", "The saved prompts could not be read: down" })]
    public async Task HomeView_TheListOfSavedPromptsSaysOnlyWhenItCannotBeRead(bool fails, string[] said)
    {
        WorkspaceInfo workspace = Repository();

        if (fails)
        {
            connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("down"));
        }
        else
        {
            connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        }

        string[] shown = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 390, ClientLayout.Tabs);
            TouchButton button = screen.Named<TouchButton>("SavedPromptsButton");
            Click(screen.Window, button);
            Control content = (Control)((Flyout)button.Flyout!).Content!;
            string[] Said() => [.. content.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text!)];
            Wait(() => Said().SequenceEqual(said), 5000);
            return Said();
        });

        Assert.Equal(said, shown);
    }

    [Theory]
    [InlineData(360, true)]
    [InlineData(1280, false)]
    public async Task HomeView_ARightClickOrAHeldFingerOnTheSavedPromptsButtonCombinesPromptsAndThenOpensSendOptions(int width, bool touch)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(offered);
        List<string> sent = [];
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback<Guid, string, CancellationToken>((_, text, _) => sent.Add(text)).Returns(Task.CompletedTask);

        (bool[] opened, string[] listed, string[] problems, bool[] choosing, bool[] continued, string[] titleProblems, bool[] kept, bool[] keys) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            Window window = screen.Window;
            TouchButton button = screen.Named<TouchButton>("SavedPromptsButton");
            PromptCombinerViewModel combiner = screen.Model.Active!.PromptCombiner;
            SendOptionsViewModel options = screen.Model.Active.SendOptions;
            Grid panel = screen.Named<Grid>("CombinePromptsPanel");
            bool closedFirst = !panel.IsVisible;

            if (touch)
            {
                button.HoldDelay = TimeSpan.FromMilliseconds(30);
                Avalonia.Input.Pointer pointer = Finger();
                Press(button, window, pointer);
                Wait(() => combiner.IsOpen, 10000);
                screen.Settle();
                Lift(button, window, pointer);
            }
            else
            {
                RightClick(window, button);
            }

            CheckBox[] Choices() => [.. panel.GetVisualDescendants().OfType<CheckBox>().Where(box => box.IsEffectivelyVisible)];
            Wait(() => Choices().Length == offered.Length + 1, 5000);
            screen.Settle();
            // Neither the click's list nor anything chosen comes with it.
            bool[] opened = [closedFirst, panel.IsVisible, !PromptsAreOpen(screen), !options.IsOpen, Choices().All(box => box.IsChecked == false)];
            string[] listed = [.. Choices().Select(box => box.GetVisualDescendants().OfType<TextBlock>().First().Text!)];
            Border card = screen.Named<Border>("CombinePromptsCard");
            string[] problems = screen.Misplaced(card);

            TouchButton confirm = Within<TouchButton>(screen, "CombinePromptsPanel", "PromptListingConfirm");
            TextBox own = Within<TextBox>(screen, "CombinePromptsPanel", "ListedCustomPrompt");
            bool disabled = !confirm.IsEffectivelyEnabled && !own.IsEffectivelyVisible;
            Click(window, Choices()[0]);
            Click(window, Choices()[1]);
            bool enabled = confirm.IsEffectivelyEnabled;
            Click(window, Choices()[2]);
            screen.Settle();
            bool typing = own.IsEffectivelyVisible && own.IsFocused;
            window.KeyTextInput("and test it");
            screen.Settle();
            bool[] choosing = [disabled, enabled, typing, combiner.CustomPrompt == "and test it", screen.Misplaced(card).Length == 0];

            Click(window, confirm);
            Wait(() => options.IsOpen && options.ConfirmCommand.CanExecute(null), 10000);
            screen.Settle();
            bool[] continued = [!panel.IsVisible, MadeOf(screen, "SendOptionsPanel") == $"{offered[0].Name} + {offered[1].Name} + Custom", options.IsSend, sent.Count == 0];
            string[] titleProblems = screen.Misplaced(screen.Named<Border>("SendOptionsCard"));

            window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
            screen.Settle();
            bool left = !options.IsOpen;
            combiner.OpenCommand.Execute(null);
            Wait(() => Choices().Length == offered.Length + 1, 5000);
            screen.Settle();
            bool[] kept = [left, Choices().All(box => box.IsChecked == true), own.Text == "and test it"];

            window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
            screen.Settle();
            bool escaped = !panel.IsVisible && !options.IsOpen;
            combiner.OpenCommand.Execute(null);
            screen.Settle();
            window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
            Wait(() => options.IsOpen, 10000);
            screen.Settle();
            bool[] keys = [escaped, !panel.IsVisible, sent.Count == 0];

            return (opened, listed, problems, choosing, continued, titleProblems, kept, keys);
        });

        Assert.Equal([true, true, true, true, true], opened);
        Assert.Equal([.. offered.Select(prompt => prompt.Name), "Custom"], listed);
        Assert.Empty(problems);
        Assert.Equal([true, true, true, true, true], choosing);
        Assert.Equal([true, true, true, true], continued);
        Assert.Empty(titleProblems);
        Assert.Equal([true, true, true], kept);
        Assert.Equal([true, true, true], keys);
    }

    [Fact]
    public async Task HomeView_WhatTheMouseIsOverStandsOutFromEveryBackgroundAndWhatIsOnKeepsShowingSo()
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(offered);
        connection.Setup(x => x.GetSavedInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([Kept("kept")]);

        (double weakest, string[] shown) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 1280, ClientLayout.Panels);
            Avalonia.Media.Color Of(string resource) => ((Avalonia.Media.ISolidColorBrush)Avalonia.Application.Current!.FindResource(resource)!).Color;
            double Light(Avalonia.Media.Color color)
            {
                double Part(byte value) => value <= 10 ? value / 255.0 / 12.92 : Math.Pow(((value / 255.0) + 0.055) / 1.055, 2.4);
                return (0.2126 * Part(color.R)) + (0.7152 * Part(color.G)) + (0.0722 * Part(color.B));
            }

            double weakest = new[] { "Background", "Surface", "Elevated" }.Min(back => (Light(Of("Hover")) + 0.05) / (Light(Of(back)) + 0.05));

            // Which of the colors a button shows while the mouse is over it.
            string Over(Button button)
            {
                Window over = WindowOf(button);
                over.MouseMove(Center(over, button));
                screen.Settle();
                Avalonia.Media.Color color = ((Avalonia.Media.ISolidColorBrush)button.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(presenter => presenter.Name == "PART_ContentPresenter").Background!).Color;
                Assert.True(button.IsPointerOver);
                return new[] { "Hover", "Selection", "Background" }.FirstOrDefault(name => Of(name) == color) ?? color.ToString();
            }

            List<string> shown = [$"saved prompt {Over(OpenPrompts(screen)[0])}"];
            ((Flyout)screen.Named<TouchButton>("SavedPromptsButton").Flyout!).Hide();
            screen.Settle();
            TouchButton Tab(string text) => screen.Window.GetVisualDescendants().OfType<TouchButton>().Single(button => button.IsEffectivelyVisible && button.Classes.Contains("tab") && Equals(button.Content, text));
            shown.Add($"tab {Over(Tab("Script"))}");
            shown.Add($"selected tab {Over(Tab("Chat"))}");
            Avalonia.Controls.Primitives.ToggleButton hidden = screen.Window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Single(button => Equals(ToolTip.GetTip(button), "See hidden files"));
            hidden.IsChecked = false;
            screen.Settle();
            shown.Add($"toggle {Over(hidden)}");
            hidden.IsChecked = true;
            screen.Settle();
            shown.Add($"toggle that is on {Over(hidden)}");
            screen.Model.Active!.Chat.ToggleStoredInputsCommand.Execute(null);
            Wait(() => screen.Window.GetVisualDescendants().OfType<TouchButton>().Any(button => button.Name == "OpenStoredInputButton" && button.IsEffectivelyVisible), 5000);
            screen.Settle();
            // The whole card highlights, not only the part that takes the input.
            TouchButton load = screen.Named<TouchButton>("OpenStoredInputButton");
            string part = Over(load);
            Avalonia.Media.Color card = ((Avalonia.Media.ISolidColorBrush)screen.Named<Border>("StoredInput").Background!).Color;
            shown.Add($"stored input {(card == Of("Hover") ? "Hover" : card.ToString())} {(part == Avalonia.Media.Colors.Transparent.ToString() ? "alone" : part)}");
            screen.Model.Active.Chat.ToggleStoredInputsCommand.Execute(null);
            screen.Model.Sessions.IsOpen = true;
            screen.Settle();
            shown.Add($"selected session {Over(screen.Window.GetVisualDescendants().OfType<TouchButton>().First(button => button.IsEffectivelyVisible && button.Classes.Contains("session") && button.Classes.Contains("on")))}");
            return (weakest, shown.ToArray());
        });

        // The faintest highlight there was could not be told from what it lay on: 1 is no difference at all.
        Assert.True(weakest >= 1.4, $"The hover highlight has a contrast of only {weakest:0.00}.");
        Assert.Equal(["saved prompt Hover", "tab Hover", "selected tab Background", "toggle Hover", "toggle that is on Selection", "stored input Hover alone", "selected session Selection"], shown);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task SendOptions_NamesThePartsOfItsPromptEachWithAllOfItInATooltipAndEditsThemInAListingOverIt(int width)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(offered);

        (string[] named, string[] tips, bool[] hovered, bool[] tapped, string[] problems, bool[] editing, string edited, bool[] gone) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            Window window = screen.Window;
            SendOptionsViewModel options = screen.Model.Active!.SendOptions;
            _ = options.Open([.. offered.Select(PromptPart.From), new PromptPart { Text = "and test it" }]);
            Wait(() => options.ConfirmCommand.CanExecute(null), 5000);
            screen.Settle();
            TouchButton[] labels = PromptLabels(screen, "SendOptionsPanel");
            string[] named = [.. labels.Select(label => label.GetVisualDescendants().OfType<TextBlock>().First().Text!)];
            // What a tooltip says is there once it is open.
            string[] tips = [.. labels.Select(label =>
            {
                ToolTip.SetIsOpen(label, true);
                screen.Settle();
                string said = ((TextBlock)ToolTip.GetTip(label)!).Text!;
                ToolTip.SetIsOpen(label, false);
                screen.Settle();
                return said;
            })];
            string[] problems = screen.Misplaced(screen.Named<Border>("SendOptionsCard"));

            ToolTip.SetShowDelay(labels[1], 0);
            bool closedFirst = !ToolTip.GetIsOpen(labels[1]);
            window.MouseMove(Center(window, labels[1]));
            Wait(() => ToolTip.GetIsOpen(labels[1]), 5000);
            screen.Settle();
            TextBlock tip = (TextBlock)ToolTip.GetTip(labels[1])!;
            // The whole of a long prompt shows, wrapped rather than cut short.
            bool[] hovered = [closedFirst, ToolTip.GetIsOpen(labels[1]), tip.IsEffectivelyVisible, tip.TextWrapping == Avalonia.Media.TextWrapping.Wrap, tip.Bounds.Height > 30];
            window.MouseMove(new Avalonia.Point(2, 2));
            screen.Settle();
            ToolTip.SetIsOpen(labels[1], false);

            // A finger cannot hover, so a tap opens it too.
            ToolTip.SetShowDelay(labels[2], 60000);
            Avalonia.Input.Pointer finger = Finger();
            Press(labels[2], window, finger);
            Lift(labels[2], window, finger);
            screen.Settle();
            bool opened = ToolTip.GetIsOpen(labels[2]);
            // The next press anywhere closes it, which a finger has no other way to do.
            Click(window, screen.Named<Grid>("SendOptionsPanel").GetVisualDescendants().OfType<TextBlock>().First(block => block.Text == "Repeat"));
            screen.Settle();
            bool[] tapped = [opened, !ToolTip.GetIsOpen(labels[2]), options.IsOpen];

            // Enter on the button that edits does what it says, and sends nothing.
            Within<TouchButton>(screen, "SendOptionsPanel", "EditPromptButton").Focus();
            screen.Settle();
            window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
            window.KeyRelease(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
            Grid listing = screen.Named<Grid>("PromptEditorPanel");
            CheckBox[] Choices() => [.. listing.GetVisualDescendants().OfType<CheckBox>().Where(box => box.IsEffectivelyVisible)];
            Wait(() => Choices().Length == offered.Length + 1, 5000);
            screen.Settle();
            bool[] editing = [listing.IsVisible, options.IsOpen, Choices().All(box => box.IsChecked == true), screen.Misplaced(screen.Named<Border>("PromptEditorCard")).Length == 0];
            // The click lands in the listing, which lies over Send Options.
            Click(window, Choices()[0]);
            Click(window, Within<TouchButton>(screen, "PromptEditorPanel", "PromptListingConfirm"));
            screen.Settle();
            string edited = MadeOf(screen, "SendOptionsPanel");

            TouchButton last = PromptLabels(screen, "SendOptionsPanel")[0];
            Click(window, last);
            screen.Settle();
            bool shown = ToolTip.GetIsOpen(last);
            options.CancelCommand.Execute(null);
            screen.Settle();
            bool[] gone = [shown, !listing.IsVisible, !ToolTip.GetIsOpen(last)];

            return (named, tips, hovered, tapped, problems, editing, edited, gone);
        });

        Assert.Equal([.. offered.Select(prompt => prompt.Name), "Custom"], named);
        Assert.Equal([.. offered.Select(prompt => prompt.Prompt), "and test it"], tips);
        Assert.Equal([true, true, true, true, true], hovered);
        Assert.Equal([true, true, true], tapped);
        Assert.Empty(problems);
        Assert.Equal([true, true, true, true], editing);
        Assert.Equal($"{offered[1].Name} + Custom", edited);
        Assert.Equal([true, true, true], gone);
    }

    [Fact]
    public async Task HomeView_StartsALoopFromSendOptionsAndShowsItInTheHeaderWithAButtonToCancelIt()
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(offered);
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "Session", PercentUsed = 10, WindowMinutes = 300 }] });

        (bool[] idle, int conditions, bool[] fields, bool[] looping, bool repeat, bool[] working) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 900, ClientLayout.Tabs);
            HomeViewModel model = screen.Model;
            Window window = screen.Window;
            TouchButton? Find(string tip) => window.GetVisualDescendants().OfType<TouchButton>().FirstOrDefault(button => button.IsEffectivelyVisible && ToolTip.GetTip(button)?.ToString()?.StartsWith(tip, StringComparison.Ordinal) == true);
            bool Indicator() => window.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(path => path.Name == "LoopIndicator" && path.IsEffectivelyVisible);
            bool[] idle = [Find("Saved Prompts") is not null && Find("Resume the") is null && Find("Pause the") is null, Find("Loop: send") is not null, Find("Send Options") is not null, Find("Cancel the loop") is not null, Indicator()];

            TouchButton review = OpenPrompts(screen)[0];
            RightClick(WindowOf(review), review);
            screen.Settle();
            SendOptionsViewModel panel = model.Active!.SendOptions;
            bool opened = panel.IsOpen && panel.IsSend && MadeOf(screen, "SendOptionsPanel") == "Review" && !PanelShows(screen, "review it");
            panel.IsRepeat = true;
            screen.Settle();
            Grid shown = screen.Named<Grid>("SendOptionsPanel");
            bool Shown<T>() where T : Avalonia.Visual => shown.GetVisualDescendants().OfType<T>().Any(item => item.IsEffectivelyVisible);
            int conditions = panel.Loop.Conditions.Count;
            // What is submitted cannot be changed: nothing offers another prompt or a box to write one.
            bool fixedPrompt = !shown.GetVisualDescendants().OfType<RadioButton>().Any(radio => radio.IsEffectivelyVisible && radio.Content is "Review" or "Expand" or "Custom") && !shown.GetVisualDescendants().OfType<TextBox>().Any(box => box.IsEffectivelyVisible && box.AcceptsReturn);
            panel.Loop.SelectedCondition = panel.Loop.Conditions.Single(choice => choice.Condition == LoopCondition.UntilTime);
            screen.Settle();
            bool timePicker = Shown<DatePicker>() && Shown<TimePicker>();
            panel.Loop.SelectedCondition = panel.Loop.Conditions.Single(choice => choice.Condition == LoopCondition.UntilWindow);
            screen.Settle();
            bool windowPicker = shown.GetVisualDescendants().OfType<ComboBox>().Any(box => box.IsEffectivelyVisible && box.ItemsSource is IReadOnlyList<string>);
            bool[] fields = [opened, fixedPrompt, timePicker, windowPicker, Equals(screen.Named<Button>("SendOptionsConfirm").Content, "Start Loop")];
            panel.CancelCommand.Execute(null);

            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = workspace.Id, Loop = new LoopInfo { Settings = new LoopSettings { Prompt = "x", IntervalSeconds = 600, Condition = LoopCondition.Runs, Runs = 4 }, StartedAt = DateTimeOffset.UtcNow, Runs = 2 } });
            screen.Settle();
            bool[] looping = [Find("Cancel the loop") is not null, Indicator(), model.Active.LoopTip.Contains("2 runs so far", StringComparison.Ordinal)];
            model.Active.OpenSendOptionsCommand.Execute(null);
            screen.Settle();
            bool repeat = Within<RadioButton>(screen, "SendOptionsPanel", "SendRepeating").IsEffectivelyEnabled;
            panel.CancelCommand.Execute(null);
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = workspace.Id });
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = true });
            screen.Settle();
            bool[] working = [Find("Stop the work") is not null, Find("Saved Prompts") is not null, Find("Pause the") is { } pause && pause.Classes.Contains("primary"), Find("Resume the") is not null];
            return (idle, conditions, fields, looping, repeat, working);
        });

        Assert.Equal([true, false, false, false, false], idle);
        Assert.Equal(5, conditions);
        Assert.Equal([true, true, true, true, true], fields);
        Assert.Equal([true, true, true], looping);
        Assert.False(repeat);
        Assert.Equal([true, true, true, false], working);
        connection.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(360, 0, "Transparent")]
    [InlineData(360, 40, "Transparent")]
    [InlineData(1200, 40, "Transparent")]
    [InlineData(1200, 50, "Transparent")]
    [InlineData(1200, 60, "#ffa85d00")]
    [InlineData(1200, 90, "#ffc62828")]
    public async Task HomeView_KeepsTheUsageIconWhiteOnABackingColoredByPaceAlsoWhileTheTopBarIsColoredForWork(int width, int used, string color)
    {
        WorkspaceInfo workspace = Repository();
        // Half of the window has passed.
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "Session", PercentUsed = used, WindowMinutes = 300, ResetsAt = DateTimeOffset.UtcNow.AddMinutes(150) }] });

        (string[] idle, string[] working, bool inside, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            string Hex(Avalonia.Media.IBrush? brush) => brush is Avalonia.Media.ISolidColorBrush solid ? solid.Color.ToString() : "none";
            string[] Colors() => [Hex(screen.Named<Avalonia.Controls.Shapes.Path>("UsageIcon").Stroke), Hex(screen.Named<Border>("UsageBacking").Background)];

            string[] idle = Colors();
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = true });
            screen.Settle();

            Border backing = screen.Named<Border>("UsageBacking");
            Avalonia.Controls.Shapes.Path icon = screen.Named<Avalonia.Controls.Shapes.Path>("UsageIcon");
            Avalonia.Point corner = Avalonia.VisualExtensions.TranslatePoint(icon, new Avalonia.Point(), backing)!.Value;
            bool inside = backing.Bounds.Size == new Avalonia.Size(28, 28) && corner.X >= 0 && corner.Y >= 0 && corner.X + icon.Bounds.Width <= 28 && corner.Y + icon.Bounds.Height <= 28;
            return (idle, Colors(), inside, screen.Misplaced((Control)backing.GetVisualAncestors().OfType<TouchButton>().First().Parent!));
        });

        Assert.Equal(["White", color], idle);
        Assert.Equal(["White", color], working);
        Assert.True(inside);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(360, ClientLayout.Tabs)]
    [InlineData(1200, ClientLayout.Panels)]
    public async Task HomeView_ListsEachUsageWindowAsABarMarkedAtHowFarThroughItsTimeItIs(int width, ClientLayout layout)
    {
        Repository();
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus
        {
            Service = AiService.ClaudeCode,
            Windows =
            [
                new UsagePeriod { Name = "Session", PercentUsed = 40, WindowMinutes = 300, ResetsAt = DateTimeOffset.UtcNow.AddMinutes(75) },
                new UsagePeriod { Name = "Week", PercentUsed = 95, WindowMinutes = 10080 },
                new UsagePeriod { Name = "Week (Opus)", PercentUsed = 5, WindowMinutes = 10080, Scope = "Opus", ResetsAt = DateTimeOffset.UtcNow.AddDays(3.5) }
            ]
        });

        (string[] fills, int?[] marks, string?[] tips, double[] widths, int revealable, string[] before, string[] after, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, layout);
            screen.Model.ToggleUsageCommand.Execute(null);
            screen.Settle();
            Border card = screen.Named<Border>("UsageCard");
            UsageBar[] bars = [.. card.GetVisualDescendants().OfType<UsageBar>()];
            TouchButton[] resets = [.. card.GetVisualDescendants().OfType<TouchButton>().Where(button => button.IsEffectivelyVisible)];
            string[] Exact() => [.. card.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && block.Classes.Contains("usageExact")).Select(block => block.Text!.Split(' ')[0])];
            string[] before = Exact();
            // Read first: the tap lists the windows anew, and what is gone has no colors.
            string[] fills = [.. bars.Select(bar => ((Avalonia.Media.ISolidColorBrush)bar.Fill!).Color.ToString())];
            int?[] marks = [.. bars.Select(bar => bar.Passed)];
            string?[] tips = [.. bars.Select(bar => ToolTip.GetTip(bar)?.ToString())];
            double[] widths = [.. bars.Select(bar => bar.Bounds.Width)];
            resets[0].Command!.Execute(null);
            screen.Settle();
            return (fills, marks, tips, widths, resets.Length, before, Exact(), screen.Misplaced(card));
        });

        Assert.Equal(["#ff007acc", "#ffc74e39", "#ff007acc"], fills);
        Assert.Equal([75, null, 50], marks);
        Assert.Equal("40% used, 75% of time passed|95% used|5% used, 50% of time passed", string.Join('|', tips));
        Assert.All(widths, bar => Assert.True(bar >= 40));
        Assert.Equal(2, revealable);
        Assert.Empty(before);
        Assert.Equal(["Resets"], after);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TextBox_AsksThePhonesKeyboardForANewLineKeyOnlyWhenItTakesSeveralLines(bool lines)
    {
        (bool multiline, Avalonia.Input.TextInput.TextInputReturnKeyType key) = await fixture.Run(() =>
        {
            TextBox box = new() { AcceptsReturn = lines };
            Window window = new() { Content = box };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            // What the platform is told once the box takes the keyboard.
            Avalonia.Input.TextInput.TextInputOptions options = Avalonia.Input.TextInput.TextInputOptions.FromStyledElement(box);
            window.Close();
            return (options.Multiline, options.ReturnKeyType);
        });

        // Left at its default, the Android keyboard gets a new line key for several lines and Done, which closes it, for one.
        Assert.Equal((lines, Avalonia.Input.TextInput.TextInputReturnKeyType.Default), (multiline, key));
    }

    [Fact]
    public async Task HomeView_TheMessageBoxAsksThePhonesKeyboardForANewLineKey()
    {
        Repository();

        bool multiline = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 390, ClientLayout.Tabs);
            return Avalonia.Input.TextInput.TextInputOptions.FromStyledElement(screen.Named<TextBox>("ChatInput")).Multiline;
        });

        Assert.True(multiline);
    }

    [Theory]
    [InlineData("ResumeButton", 360, true)]
    [InlineData("ResumeButton", 1280, false)]
    [InlineData("ResumeAutomationButton", 360, true)]
    [InlineData("ResumeAutomationButton", 1280, false)]
    [InlineData("PauseResumeButton", 360, true)]
    [InlineData("PauseResumeButton", 1280, false)]
    [InlineData("QueueResumeButton", 360, true)]
    [InlineData("QueueResumeButton", 1280, false)]
    public async Task HomeView_ARightClickOrAHeldFingerOnAnyResumeButtonOffersToGoOnWithAnotherModel(string name, int width, bool touch)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetAgenda(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new Agenda { IsStopped = true, IsPaused = true, Status = "Paused", Items = [new AgendaItem { Kind = AgendaKind.Queued, Id = Guid.NewGuid(), Title = "later" }] });
        connection.Setup(x => x.GetSavedInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([Queued("later")]);
        connection.Setup(x => x.GetHistory(workspace.Id, It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [new ChatMessage { Role = MessageRole.User, Text = "go" }, new ChatMessage { Role = MessageRole.Assistant, Text = "The user paused the work.", IsPause = true }] });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { Model = "opus", ModelVersion = "5.5", Effort = "high" });
        connection.Setup(x => x.ListModels(null, workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new TestModels().Of(AiService.ClaudeCode));
        List<RunChoice?> resumed = [];
        connection.Setup(x => x.ResumeAutomation(workspace.Id, It.IsAny<RunChoice?>(), It.IsAny<CancellationToken>())).Callback((Guid _, RunChoice? run, CancellationToken _) => resumed.Add(run)).Returns(Task.CompletedTask);

        (bool[] opened, string[] shown, string[] problems, int early, bool closed) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            Window window = screen.Window;
            ChatViewModel chat = screen.Model.Active!.Chat;
            Wait(() => chat.PauseNote is not null, 10000);
            chat.IsStoredInputsOpen = name == "QueueResumeButton";
            screen.Settle();
            TouchButton button = window.GetVisualDescendants().OfType<TouchButton>().Single(found => found.Name == name && found.IsEffectivelyVisible);

            if (touch)
            {
                button.HoldDelay = TimeSpan.FromMilliseconds(30);
                Avalonia.Input.Pointer pointer = Finger();
                Press(button, window, pointer);
                Wait(() => chat.ResumeOptions.IsOpen, 10000);
                screen.Settle();
                Lift(button, window, pointer);
            }
            else
            {
                RightClick(window, button);
            }

            Wait(() => chat.ResumeOptions.Run.Models.Count > 1, 10000);
            screen.Settle();
            Border card = screen.Named<Border>("ResumeOptionsCard");
            // Lifting a finger leaves the keyboard with the button it was on.
            bool[] opened = [chat.ResumeOptions.IsOpen, card.IsEffectivelyVisible, touch || card.IsKeyboardFocusWithin];
            string[] shown = [.. card.GetVisualDescendants().OfType<ComboBox>().Where(box => box.IsEffectivelyVisible).Select(box => ((Choice<string?>)box.SelectedItem!).Name), .. card.GetVisualDescendants().OfType<Button>().Where(item => item.IsEffectivelyVisible).Select(item => $"{item.Content}")];
            string[] problems = screen.Misplaced(card);
            int early = resumed.Count;
            chat.ResumeOptions.Run.SelectedModel = chat.ResumeOptions.Run.Models.Single(model => model.Name == "Fable");
            screen.Settle();
            Click(window, Within<TouchButton>(screen, "ResumeOptionsPanel", "ResumeOptionsConfirm"));
            Wait(() => resumed.Count > 0, 10000);
            screen.Settle();
            return (opened, shown, problems, early, !card.IsEffectivelyVisible);
        });

        Assert.Equal([true, true, true], opened);
        Assert.Equal(["Opus", "5.5", "High", "Cancel", "Resume"], shown);
        Assert.Empty(problems);
        Assert.Equal((0, true), (early, closed));
        Assert.Equal([new RunChoice { Model = "fable", Effort = "high" }], resumed);
    }

    [Theory]
    [InlineData(Avalonia.Input.Key.Escape, 0)]
    [InlineData(Avalonia.Input.Key.Enter, 1)]
    public async Task ResumeOptions_EnterResumesAndEscapeLeavesThem(Avalonia.Input.Key key, int times)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetAgenda(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new Agenda { IsStopped = true, IsPaused = true });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { Model = "opus", Effort = "high" });
        connection.Setup(x => x.ListModels(null, workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new TestModels().Of(AiService.ClaudeCode));

        bool open = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 1280);
            ResumeOptionsViewModel options = screen.Model.Active!.Chat.ResumeOptions;
            Wait(() => screen.Model.Active.Chat.IsPaused, 10000);
            options.OpenCommand.Execute(null);
            Wait(() => options.ResumeCommand.CanExecute(null), 10000);
            screen.Settle();
            screen.Window.KeyPress(key, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
            screen.Settle();
            return options.IsOpen;
        });

        Assert.False(open);
        connection.Verify(x => x.ResumeAutomation(workspace.Id, null, It.IsAny<CancellationToken>()), Times.Exactly(times));
    }

    [Theory]
    [InlineData("SendButton", "do it", false, "Custom", "do it")]
    [InlineData("SendButton", "do it", true, "Custom", "do it")]
    [InlineData("0", "", false, "Review", "review it")]
    [InlineData("0", "", true, "Review", "review it")]
    [InlineData("1", "", false, "A saved prompt with a name far too long to fit the width of the list it is shown in", "a prompt that goes on")]
    [InlineData("1", "", true, "A saved prompt with a name far too long to fit the width of the list it is shown in", "a prompt that goes on")]
    public async Task MessageBox_ARightClickOrAHeldFingerOnASubmitButtonOpensSendOptionsForWhatItSubmitsAndSubmitsNothing(string name, string typed, bool touch, string kind, string submitted)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(offered);

        (bool open, bool now, string shownKind, bool ready, bool showsContent, string input) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 390, ClientLayout.Tabs);
            screen.Model.Active!.Chat.Input = typed;
            screen.Settle();
            // A number names an entry of the list of saved prompts.
            TouchButton button = int.TryParse(name, out int entry) ? OpenPrompts(screen)[entry] : screen.Named<TouchButton>(name);
            Window over = WindowOf(button);
            SendOptionsViewModel panel = screen.Model.Active.SendOptions;

            if (touch)
            {
                button.HoldDelay = TimeSpan.FromMilliseconds(30);
                Avalonia.Input.Pointer pointer = Finger();
                Press(button, over, pointer);
                Wait(() => panel.IsOpen, 10000);
                screen.Settle();

                // The list is gone by now, and with it what the finger is on.
                if (TopLevel.GetTopLevel(button) is not null && button.IsEffectivelyVisible)
                {
                    Lift(button, over, pointer);
                }
            }
            else
            {
                RightClick(over, button);
            }

            Wait(() => panel.ConfirmCommand.CanExecute(null), 10000);
            screen.Settle();
            return (panel.IsOpen, panel.IsSend, MadeOf(screen, "SendOptionsPanel"), panel.ConfirmCommand.CanExecute(null), PanelShows(screen, submitted), screen.Model.Active.Chat.Input);
        });

        Assert.Equal((true, true, kind, true, false, typed), (open, now, shownKind, ready, showsContent, input));
        connection.Verify(x => x.Prompt(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        connection.Verify(x => x.QueueInput(It.IsAny<Guid>(), It.IsAny<InputOptions>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("shift", false, "sent")]
    [InlineData("alt", false, "queued")]
    [InlineData("alt", true, "queued")]
    [InlineData("shift", true, "options")]
    [InlineData("button", true, "options")]
    [InlineData("button", false, "sent")]
    public async Task MessageBox_ShiftEnterAndTheSendButtonSendNowOrOfferTheOtherWaysAndAltEnterQueuesToCommit(string how, bool gitWorks, string happens)
    {
        WorkspaceInfo workspace = Repository();
        List<string> did = [];
        connection.Setup(x => x.Prompt(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).Callback(() => did.Add("sent")).Returns(Task.CompletedTask);
        connection.Setup(x => x.QueueInput(workspace.Id, new InputOptions { Text = "do it" }, null, It.IsAny<CancellationToken>())).Callback(() => did.Add("queued")).ReturnsAsync([]);

        if (gitWorks)
        {
            connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main", Busy = true });
            connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        }

        (string shown, bool open, string[] problems, string note) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 390, ClientLayout.Tabs);
            Wait(() => !gitWorks || screen.Model.Active!.State == WorkspaceState.Managing, 10000);
            TextBox box = screen.Named<TextBox>("ChatInput");
            screen.Model.Active!.Chat.Input = "do it";
            screen.Settle();
            TouchButton send = screen.Named<TouchButton>("SendButton");
            string shown = $"{screen.Model.Active.State}|{send.IsEffectivelyVisible}|{send.IsEffectivelyEnabled}|{screen.Model.Active.Chat.BlockReason}";
            SendOptionsViewModel panel = screen.Model.Active.SendOptions;

            if (how == "button")
            {
                screen.Window.MouseDown(Center(screen.Window, send), Avalonia.Input.MouseButton.Left);
                screen.Window.MouseUp(Center(screen.Window, send), Avalonia.Input.MouseButton.Left);
            }
            else
            {
                box.Focus();
                box.CaretIndex = 5;
                screen.Window.KeyPress(Avalonia.Input.Key.Enter, how == "shift" ? Avalonia.Input.RawInputModifiers.Shift : Avalonia.Input.RawInputModifiers.Alt, Avalonia.Input.PhysicalKey.Enter, null);
            }

            Wait(() => did.Count > 0 || panel.IsOpen, 10000);
            screen.Settle();
            string[] problems = panel.IsOpen ? screen.Misplaced(screen.Named<Border>("SendOptionsCard")) : [];
            return (shown, panel.IsOpen, problems, panel.IsOpen ? screen.Named<TextBlock>("SendOptionsUnavailable").Text! : string.Empty);
        });

        Assert.Equal(gitWorks ? "Managing|True|True|Git is working, wait for it to finish" : "Ready|True|True|", shown);
        Assert.Equal(happens == "options", open);
        Assert.Equal(happens == "options" ? [] : [happens], did);
        Assert.Empty(problems);
        Assert.Equal(open ? "This chat cannot take it now: git is working, wait for it to finish." : string.Empty, note);
    }

    [Theory]
    [InlineData("enter", "sent", false)]
    [InlineData("enter on a choice", "queued", false)]
    [InlineData("enter on cancel", "", false)]
    [InlineData("escape", "", false)]
    [InlineData("shift enter", "", true)]
    [InlineData("enter in the minutes", "looped 7", false)]
    [InlineData("enter in an open list", "", true)]
    public async Task SendOptions_EnterStartsWhatIsChosenAndEscapeCancelsWhileThePanelHasTheKeyboard(string how, string happens, bool stays)
    {
        WorkspaceInfo workspace = Repository();
        List<string> did = [];
        connection.Setup(x => x.Prompt(workspace.Id, "do it", It.IsAny<CancellationToken>())).Callback(() => did.Add("sent")).Returns(Task.CompletedTask);
        connection.Setup(x => x.QueueInput(workspace.Id, new InputOptions { Text = "do it" }, null, It.IsAny<CancellationToken>())).Callback(() => did.Add("queued")).ReturnsAsync([]);
        connection.Setup(x => x.StartLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<CancellationToken>())).Callback((Guid _, LoopSettings settings, CancellationToken _) => did.Add($"looped {settings.IntervalSeconds / 60}")).Returns(Task.CompletedTask);

        (bool tookKeyboard, bool open, bool gaveBack, string input) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 1200);
            TextBox box = screen.Named<TextBox>("ChatInput");
            screen.Model.Active!.Chat.Input = "do it";
            screen.Settle();
            box.Focus();
            screen.Model.Active.OpenSendOptionsCommand.Execute(null);
            screen.Settle();
            SendOptionsViewModel panel = screen.Model.Active.SendOptions;
            Border card = screen.Named<Border>("SendOptionsCard");
            Wait(() => card.IsFocused, 10000);
            bool tookKeyboard = card.IsFocused;
            Avalonia.Input.Key key = how == "escape" ? Avalonia.Input.Key.Escape : Avalonia.Input.Key.Enter;
            Avalonia.Input.RawInputModifiers modifiers = how == "shift enter" ? Avalonia.Input.RawInputModifiers.Shift : Avalonia.Input.RawInputModifiers.None;

            switch (how)
            {
                case "enter on a choice":
                    RadioButton next = card.GetVisualDescendants().OfType<RadioButton>().Single(radio => Equals(radio.Content, "Queue"));
                    next.Focus();
                    next.IsChecked = true;
                    break;
                case "enter on cancel":
                    screen.Named<TouchButton>("SendOptionsCancel").Focus();
                    break;
                case "enter in the minutes":
                    panel.IsRepeat = true;
                    screen.Settle();
                    TextBox minutes = card.GetVisualDescendants().OfType<NumericUpDown>().First(item => item.IsEffectivelyVisible).GetVisualDescendants().OfType<TextBox>().Single();
                    minutes.Focus();
                    minutes.SelectAll();
                    screen.Window.KeyTextInput("7");
                    break;
                case "enter in an open list":
                    panel.IsRepeat = true;
                    screen.Settle();
                    ComboBox ends = card.GetVisualDescendants().OfType<ComboBox>().First(item => item.IsEffectivelyVisible && item.ItemCount > 1);
                    ends.Focus();
                    ends.IsDropDownOpen = true;
                    screen.Settle();
                    ((Control)ends.ContainerFromIndex(1)!).Focus();
                    break;
            }

            screen.Settle();
            screen.Window.KeyPress(key, modifiers, key == Avalonia.Input.Key.Escape ? Avalonia.Input.PhysicalKey.Escape : Avalonia.Input.PhysicalKey.Enter, null);
            Wait(() => !panel.IsOpen, stays ? 150 : 10000);
            screen.Settle();

            if (!panel.IsOpen)
            {
                Wait(() => box.IsFocused, 10000);
            }

            return (tookKeyboard, panel.IsOpen, box.IsFocused, screen.Model.Active.Chat.Input);
        });

        Assert.True(tookKeyboard);
        Assert.Equal((stays, !stays), (open, gaveBack));
        Assert.Equal(happens.Length > 0 ? [happens] : [], did);
        Assert.Equal(happens.Length > 0 ? string.Empty : "do it", input);
    }

    [Theory]
    [InlineData(1200, true)]
    [InlineData(390, false)]
    public async Task SendOptions_ABoxWithLinesStartsANewOneOnShiftEnterAndOnAPhoneOnEnterToo(int width, bool computer)
    {
        WorkspaceInfo workspace = Repository();
        SavedInput input = Kept("port it");
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([input]);
        List<InputOptions> saved = [];
        connection.Setup(x => x.SaveInput(workspace.Id, It.IsAny<InputOptions>(), input.Id, It.IsAny<CancellationToken>())).Callback((Guid _, InputOptions options, Guid? _, CancellationToken _) => saved.Add(options)).ReturnsAsync([]);

        (string typed, bool open) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, computer ? ClientLayout.Panels : ClientLayout.Tabs);
            screen.Model.Active!.OpenStoredCommand.Execute(input);
            screen.Settle();
            SendOptionsViewModel panel = screen.Model.Active.SendOptions;
            // The panel takes the keyboard once it shows, which must not happen after the box was chosen.
            Border card = screen.Named<Border>("SendOptionsCard");
            Wait(() => card.IsFocused, 10000);
            TextBox expected = Within<TextBox>(screen, "SendOptionsPanel", "SendOptionsPromptText");
            expected.Focus();
            expected.SelectAll();
            screen.Window.KeyTextInput("one");
            screen.Window.KeyPress(Avalonia.Input.Key.Enter, computer ? Avalonia.Input.RawInputModifiers.Shift : Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
            screen.Window.KeyTextInput("two");
            screen.Settle();
            string typed = expected.Text!.Replace("\r\n", "\n");

            if (computer)
            {
                screen.Window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
                Wait(() => !panel.IsOpen, 10000);
            }

            return (typed, panel.IsOpen);
        });

        Assert.Equal(("one\ntwo", !computer), (typed, open));
        Assert.Equal(computer ? ["one\ntwo"] : [], saved.Select(options => options.Text.Replace("\r\n", "\n")));
    }

    [Theory]
    [InlineData("tap", true, 1, 0)]
    [InlineData("hold", true, 0, 1)]
    [InlineData("drag", true, 0, 0)]
    [InlineData("scroll", true, 0, 0)]
    [InlineData("hold", false, 1, 0)]
    [InlineData("right click", true, 0, 1)]
    [InlineData("right click", false, 0, 0)]
    [InlineData("menu key", true, 0, 1)]
    [InlineData("click", true, 1, 0)]
    [InlineData("right click after a hold", true, 0, 2)]
    public async Task TouchButton_GivesItsOptionsForARightClickOrAHeldFingerAndClicksOtherwise(string gesture, bool offered, int clicks, int options)
    {
        (int clicked, int asked) = await fixture.Run(() =>
        {
            int clicked = 0;
            int asked = 0;
            TouchButton button = new() { Content = "x", Width = 100, Height = 40, OptionsCommand = new AsyncCommand(_ => { asked++; return Task.CompletedTask; }, () => offered, false), HoldDelay = TimeSpan.FromMilliseconds(30) };
            button.Click += (_, _) => clicked++;
            Window window = new() { Width = 300, Height = 100, Content = button };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Avalonia.Input.Pointer pointer = Finger();

            // A hold that has options to give is waited for, however late a busy machine gets to it.
            void Hold()
            {
                Press(button, window, pointer);

                if (offered)
                {
                    Wait(() => asked > 0, 10000);
                }
                else
                {
                    Wait(() => false, 150);
                }

                Lift(button, window, pointer);
            }

            switch (gesture)
            {
                case "tap":
                    Press(button, window, pointer);
                    Lift(button, window, pointer);
                    Wait(() => false, 150);
                    break;
                case "hold":
                    Hold();
                    break;
                case "drag":
                    Press(button, window, pointer);
                    button.RaiseEvent(new Avalonia.Input.PointerEventArgs(Avalonia.Input.InputElement.PointerMovedEvent, button, pointer, window, new Avalonia.Point(20, 45), 1, new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PointerUpdateKind.LeftButtonPressed), Avalonia.Input.KeyModifiers.None));
                    Wait(() => false, 150);
                    break;
                case "scroll":
                    Press(button, window, pointer);
                    button.RaiseEvent(new Avalonia.Input.PointerCaptureLostEventArgs(button, pointer));
                    Wait(() => false, 150);
                    break;
                case "right click":
                    RightClick(window, button);
                    break;
                case "menu key":
                    button.RaiseEvent(new Avalonia.Input.ContextRequestedEventArgs());
                    break;
                case "right click after a hold":
                    Hold();
                    RightClick(window, button);
                    break;
                default:
                    window.MouseDown(Center(window, button), Avalonia.Input.MouseButton.Left);
                    window.MouseUp(Center(window, button), Avalonia.Input.MouseButton.Left);
                    break;
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.Close();
            return (clicked, asked);
        });

        Assert.Equal((clicks, options), (clicked, asked));
    }

    [Fact]
    public async Task HomeView_ShowsAnEqualHistoryTabOnlyWhenTheWorkspaceIsAGitRepository()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main", Commit = "abc1234", Message = "first", HasChanges = true });
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([new GitChange { Path = "a.txt", Status = GitChangeStatus.Modified }]);
        connection.Setup(x => x.ListFiles(workspace.Id, string.Empty, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [new FileEntry { Name = "a.txt", Path = "a.txt", IsFolder = false }] });

        (string[] labels, double[] widths, string[] versionTexts) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            model.Active!.ShowFilesCommand.Execute(null);
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            List<Button> tabs = [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("tab") && button.IsEffectivelyVisible)];
            string[] versionTexts = [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("versionSection")).SelectMany(button => button.GetVisualDescendants().OfType<TextBlock>()).Select(block => block.Text ?? string.Empty)];
            string[] labels = [.. tabs.Select(tab => tab.Content?.ToString() ?? string.Empty)];
            double[] widths = [.. tabs.Select(tab => Math.Round(tab.Bounds.Width))];
            window.Close();
            return (labels, widths, versionTexts);
        });

        Assert.Equal(["Chat", "Files", "Script", "Activity", "History"], labels);
        Assert.Single(widths.Distinct());
        Assert.Contains("main", versionTexts);
        Assert.Contains("first", versionTexts);
        Assert.Contains("abc1234", versionTexts);
        Assert.Contains("*", versionTexts);
    }

    [Fact]
    public async Task HomeView_DesktopLayoutShowsScriptTabWindowControlsAndTheHistoryGraph()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetScripts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new ScriptRuns { Runs = [new ScriptRun { Path = "a.cs", Name = "a", State = ScriptState.Succeeded, Output = "hello" }] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main", Commit = "abc1234", Message = "merge" });
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.ListFiles(workspace.Id, string.Empty, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [new FileEntry { Name = "a.cs", Path = "a.cs", IsFolder = false }] });
        GitCommit Commit(string hash, params string[] parents) => new() { Hash = hash, Subject = "commit " + hash, Author = "Ann", Date = DateTimeOffset.UnixEpoch, Parents = parents };
        connection.Setup(x => x.GetGitHistory(workspace.Id, 0, It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GitHistory { Commits = [Commit("m", "a", "b"), Commit("a", "base"), Commit("b", "base"), Commit("base")] });

        (string[] labels, int controls, int graphs, int[] lanes, string output) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            model.Active!.Scripts.Start().GetAwaiter().GetResult();
            model.Active.Files.Start().GetAwaiter().GetResult();
            model.Active.Git.History.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1280, Height = 800, Content = view };
            window.Show();
            string[] labels = [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("tab") && button.IsEffectivelyVisible).Select(button => button.Content?.ToString() ?? string.Empty)];
            int controls = window.GetVisualDescendants().OfType<WindowControlsView>().Count(item => item.IsEffectivelyVisible);
            model.Active.ShowHistoryCommand.Execute(null);
            window.UpdateLayout();
            List<GitGraphView> graphs = [.. window.GetVisualDescendants().OfType<GitGraphView>().Where(item => item.IsEffectivelyVisible)];
            model.Active.ShowScriptCommand.Execute(null);
            model.Active.Scripts.SelectedEntry = model.Active.Scripts.Entries[0];
            window.UpdateLayout();
            string output = string.Concat(window.GetVisualDescendants().OfType<SelectableTextBlock>().Where(item => item.IsEffectivelyVisible).Select(item => item.Text));
            window.Close();
            return (labels, controls, graphs.Count, graphs.Select(item => item.Row!.Lane).ToArray(), output);
        });

        Assert.Equal(["Chat", "Script", "Activity", "History"], labels);
        Assert.Equal(1, controls);
        Assert.Equal(4, graphs);
        Assert.Equal([0, 0, 1, 0], lanes);
        Assert.Contains("hello", output);
    }

    [Theory]
    [InlineData(false, 3, true)]
    [InlineData(true, 3, false)]
    [InlineData(false, 25, false)]
    public async Task TouchButton_ClicksOnATapButNeverCapturesTheFingerSoDraggingFromItScrolls(bool scrolls, int movement, bool clicks)
    {
        (bool captured, int clicked) = await fixture.Run(() =>
        {
            int count = 0;
            TouchButton button = new() { Content = "x", Width = 100, Height = 40 };
            button.Click += (_, _) => count++;
            Window window = new() { Width = 300, Height = 100, Content = button };
            window.Show();
            Avalonia.Input.Pointer pointer = new(Avalonia.Input.Pointer.GetNextFreeId(), Avalonia.Input.PointerType.Touch, true);
            Avalonia.Input.PointerPointProperties properties = new(Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PointerUpdateKind.LeftButtonPressed);
            button.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(button, pointer, window, new Avalonia.Point(20, 20), 0, properties, Avalonia.Input.KeyModifiers.None, 1) { RoutedEvent = Avalonia.Input.InputElement.PointerPressedEvent });
            bool captured = pointer.Captured is not null;
            Avalonia.Point end = new(20, 20 + movement);
            button.RaiseEvent(new Avalonia.Input.PointerEventArgs(Avalonia.Input.InputElement.PointerMovedEvent, button, pointer, window, end, 1, properties, Avalonia.Input.KeyModifiers.None));

            if (scrolls)
            {
                button.RaiseEvent(new Avalonia.Input.PointerCaptureLostEventArgs(button, pointer));
            }

            button.RaiseEvent(new Avalonia.Input.PointerReleasedEventArgs(button, pointer, window, end, 2, properties, Avalonia.Input.KeyModifiers.None, Avalonia.Input.MouseButton.Left) { RoutedEvent = Avalonia.Input.InputElement.PointerReleasedEvent });
            window.Close();
            return (captured, count);
        });

        Assert.False(captured);
        Assert.Equal(clicks ? 1 : 0, clicked);
    }

    // What the labels of a panel say its prompt is made of.
    private static TouchButton[] PromptLabels(Screen screen, string panel) => [.. screen.Named<Grid>(panel).GetVisualDescendants().OfType<TouchButton>().Where(button => button.Name == "PromptLabel" && button.IsEffectivelyVisible)];

    [Theory]
    [InlineData(360, false, false)]
    [InlineData(360, false, true)]
    [InlineData(360, true, true)]
    [InlineData(1200, false, false)]
    [InlineData(1200, true, false)]
    public async Task HomeView_ARightClickOrHeldFingerOnADrawerRowOffersItsActionsWithoutOpeningIt(int width, bool touch, bool group)
    {
        WorkspaceGroup team = new() { Id = Guid.NewGuid(), Name = "Team" };
        WorkspaceInfo focused = new() { Id = Guid.NewGuid(), Folder = "/work/alpha", LastUpdated = DateTimeOffset.UtcNow };
        WorkspaceInfo other = new() { Id = Guid.NewGuid(), Folder = "/work/beta" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [team], Workspaces = [focused, other] });

        (string[] offered, string? selected, bool open, string[] rows, bool dialog, string about) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Model.Selected = focused;
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            HomeView view = screen.Window.GetVisualDescendants().OfType<HomeView>().Single();
            ListBox list = screen.Named<ListBox>("DrawerList");
            string Rows() => string.Join(",", list.GetRealizedContainers().Cast<ListBoxItem>().OrderBy(item => item.Bounds.Y).Select(item => ((DrawerEntry)item.DataContext!).Text));
            string[] before = [Rows()];
            HoldListItem row = list.GetRealizedContainers().Cast<HoldListItem>().Single(item => ((DrawerEntry)item.DataContext!).Text == (group ? "▸ Team" : "beta"));
            TextBlock name = row.GetVisualDescendants().OfType<TextBlock>().First(block => block.IsEffectivelyVisible);

            if (touch)
            {
                row.HoldDelay = TimeSpan.FromMilliseconds(30);
                Avalonia.Input.Pointer pointer = Finger();
                Press(name, screen.Window, pointer);
                Wait(() => view.EntryMenu is not null, 10000);
                Lift(name, screen.Window, pointer);
            }
            else
            {
                RightClick(screen.Window, name);
            }

            screen.Settle();
            MenuItem[] items = [.. view.EntryMenu!.Items.Cast<MenuItem>()];
            string[] offered = [.. items.Where(item => item.IsVisible && item.IsEnabled).Select(item => item.Header!.ToString()!)];
            string? selected = (list.SelectedItem as DrawerEntry)?.Text;
            bool open = view.EntryMenu.IsOpen;
            string[] rows = [.. before, Rows()];
            items[0].Command!.Execute(items[0].CommandParameter);
            screen.Settle();
            return (offered, selected, open && screen.Model.IsDrawerOpen, rows, screen.Model.IsRenaming || screen.Model.IsRenamingGroup, screen.Model.EditedName);
        });

        Assert.Equal(group ? ["Rename", "Move Up", "Move Down", "Move to Group", "Delete"] : ["Rename", "Move to Group", "Delete"], offered);
        Assert.Equal("alpha", selected);
        Assert.True(open);
        Assert.Equal(rows[0], rows[1]);
        Assert.True(dialog);
        Assert.Equal(group ? "Team" : "beta", about);
    }

    [Theory]
    [InlineData("Move Up", -1)]
    [InlineData("Move Down", 1)]
    public async Task HomeView_AGroupsMenuMovesItAmongItsSiblings(string header, int offset)
    {
        WorkspaceGroup team = new() { Id = Guid.NewGuid(), Name = "Team" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [team], Workspaces = [] });

        await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 360, ClientLayout.Tabs);
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            HomeView view = screen.Window.GetVisualDescendants().OfType<HomeView>().Single();
            RightClick(screen.Window, screen.Named<ListBox>("DrawerList").GetRealizedContainers().Single());
            MenuItem item = view.EntryMenu!.Items.Cast<MenuItem>().Single(found => Equals(found.Header, header));
            item.Command!.Execute(item.CommandParameter);
            screen.Settle();
            return true;
        });

        connection.Verify(x => x.ShiftGroup(team.Id, offset, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HomeView_ATapOnADrawerRowStillOpensItAndAMovingFingerOffersNothing(bool moved)
    {
        WorkspaceInfo focused = new() { Id = Guid.NewGuid(), Folder = "/work/alpha", LastUpdated = DateTimeOffset.UtcNow };
        WorkspaceInfo other = new() { Id = Guid.NewGuid(), Folder = "/work/beta" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [focused, other] });

        (bool offered, string selected) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 360, ClientLayout.Tabs);
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            HomeView view = screen.Window.GetVisualDescendants().OfType<HomeView>().Single();
            HoldListItem row = screen.Named<ListBox>("DrawerList").GetRealizedContainers().Cast<HoldListItem>().Single(item => ((DrawerEntry)item.DataContext!).Text == "beta");
            row.HoldDelay = TimeSpan.FromMilliseconds(moved ? 200 : 5000);
            TextBlock name = row.GetVisualDescendants().OfType<TextBlock>().First(block => block.IsEffectivelyVisible);
            Avalonia.Input.Pointer pointer = Finger();
            Press(name, screen.Window, pointer);

            if (moved)
            {
                name.RaiseEvent(new Avalonia.Input.PointerEventArgs(Avalonia.Input.InputElement.PointerMovedEvent, name, pointer, screen.Window, Center(screen.Window, name) + new Avalonia.Point(0, 40), 1, new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PointerUpdateKind.Other), Avalonia.Input.KeyModifiers.None));
                Wait(() => false, 400);
                name.RaiseEvent(new Avalonia.Input.PointerCaptureLostEventArgs(name, pointer));
            }
            else
            {
                Lift(name, screen.Window, pointer);
            }

            screen.Settle();
            return (view.EntryMenu is not null, screen.Model.Selected!.Name);
        });

        Assert.False(offered);
        Assert.Equal(moved ? "alpha" : "beta", selected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HomeView_ARunningRowOffersTheActionsToo(bool touch)
    {
        WorkspaceInfo focused = new() { Id = Guid.NewGuid(), Folder = "/work/alpha" };
        WorkspaceInfo working = new() { Id = Guid.NewGuid(), Folder = "/work/beta" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [focused, working], Busy = [working.Id] });

        (string[] offered, string selected) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 360, ClientLayout.Tabs);
            screen.Model.Selected = focused;
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            HomeView view = screen.Window.GetVisualDescendants().OfType<HomeView>().Single();
            TouchButton row = screen.Named<ItemsControl>("RunningList").GetVisualDescendants().OfType<TouchButton>().Single();

            if (touch)
            {
                row.HoldDelay = TimeSpan.FromMilliseconds(30);
                Avalonia.Input.Pointer pointer = Finger();
                Press(row, screen.Window, pointer);
                Wait(() => view.EntryMenu is not null, 10000);
                Lift(row, screen.Window, pointer);
            }
            else
            {
                RightClick(screen.Window, row);
            }

            screen.Settle();
            return (view.EntryMenu!.Items.Cast<MenuItem>().Where(item => item.IsVisible && item.IsEnabled).Select(item => item.Header!.ToString()!).ToArray(), screen.Model.Selected!.Name);
        });

        // A busy workspace can only be filed elsewhere.
        Assert.Equal(["Move to Group"], offered);
        Assert.Equal("alpha", selected);
    }

    private static string MadeOf(Screen screen, string panel) => string.Join(" + ", PromptLabels(screen, panel).Select(label => label.GetVisualDescendants().OfType<TextBlock>().First().Text));

    // Something in a panel that others have too.
    private static T Within<T>(Screen screen, string panel, string name) where T : Control => screen.Named<Grid>(panel).GetVisualDescendants().OfType<T>().Single(found => found.Name == name);

    // Whether a text is written anywhere on the Send Options panel.
    private static bool PanelShows(Screen screen, string text) => screen.Named<Grid>("SendOptionsPanel").GetVisualDescendants().OfType<Control>().Any(item => item.IsEffectivelyVisible && (item is TextBlock block && block.Text?.Contains(text, StringComparison.Ordinal) == true || item is TextBox box && box.Text?.Contains(text, StringComparison.Ordinal) == true));

    private static Avalonia.Input.Pointer Finger() => new(Avalonia.Input.Pointer.GetNextFreeId(), Avalonia.Input.PointerType.Touch, true);

    private static Avalonia.Point Center(Window window, Control control) => Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static void Press(Control control, Window window, Avalonia.Input.Pointer pointer) => control.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(control, pointer, window, Center(window, control), 0, new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PointerUpdateKind.LeftButtonPressed), Avalonia.Input.KeyModifiers.None, 1) { RoutedEvent = Avalonia.Input.InputElement.PointerPressedEvent });

    private static void Lift(Control control, Window window, Avalonia.Input.Pointer pointer) => control.RaiseEvent(new Avalonia.Input.PointerReleasedEventArgs(control, pointer, window, Center(window, control), 2, new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PointerUpdateKind.LeftButtonReleased), Avalonia.Input.KeyModifiers.None, Avalonia.Input.MouseButton.Left) { RoutedEvent = Avalonia.Input.InputElement.PointerReleasedEvent });

    private static void RightClick(Window window, Control control)
    {
        Avalonia.Point at = Center(window, control);
        window.MouseDown(at, Avalonia.Input.MouseButton.Right);
        window.MouseUp(at, Avalonia.Input.MouseButton.Right);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static void Wait(Func<bool> done, int milliseconds = 2000)
    {
        for (int waited = 0; waited < milliseconds && !done(); waited += 10)
        {
            Thread.Sleep(10);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FilePreviews_ScrollBothWaysFromAnywhereWithTheSidewaysBarAlwaysInViewAndTheNumbersStayPut(bool diff)
    {
        string longLine = string.Join(' ', Enumerable.Repeat("word", 80));
        string text = string.Join('\n', Enumerable.Range(0, 120).Select(number => $"{number} {longLine}"));

        (double extentHeight, double viewportHeight, double extentWidth, double viewportWidth, double barBottom, double height, double shifted, int scrollers) = await fixture.Run(() =>
        {
            Control view = diff
                ? new DiffView { Diff = new GitDiff { Path = "a.txt", Lines = [.. Enumerable.Range(0, 120).Select(number => new GitDiffLine { Kind = GitDiffKind.Unchanged, OldNumber = number + 1, NewNumber = number + 1, Text = $"{number} {longLine}" })] } }
                : new SyntaxView { File = new FileContent { Path = "a.txt", Text = text } };
            Window window = new() { Width = 400, Height = 300, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            ScrollViewer scroller = view.GetVisualDescendants().OfType<ScrollViewer>().First();
            Avalonia.Controls.Primitives.ScrollBar bar = scroller.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>().First(item => item.Orientation == Avalonia.Layout.Orientation.Horizontal);
            double barBottom = Avalonia.VisualExtensions.TranslatePoint(bar, new Avalonia.Point(0, bar.Bounds.Height), view)?.Y ?? -1;
            scroller.Offset = new Avalonia.Vector(60, 0);
            window.UpdateLayout();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            double shifted = view.GetVisualDescendants().OfType<Border>().Select(border => border.RenderTransform).OfType<Avalonia.Media.TranslateTransform>().First().X;
            (double, double, double, double, double, double, double, int) result = (scroller.Extent.Height, scroller.Viewport.Height, scroller.Extent.Width, scroller.Viewport.Width, barBottom, view.Bounds.Height, shifted, view.GetVisualDescendants().OfType<ScrollViewer>().Count());
            window.Close();
            return result;
        });

        Assert.True(extentHeight > viewportHeight * 3);
        Assert.True(extentWidth > viewportWidth * 2);
        Assert.InRange(barBottom, height - 2, height + 2);
        Assert.Equal(60, shifted);
        Assert.Equal(1, scrollers);
    }

    [Fact]
    public async Task EveryPieceOfSelectableTextTheClientShowsIgnoresASingleTouch()
    {
        (int plain, int safe) = await fixture.Run(() =>
        {
            MarkdownView view = new() { Source = "# Title\n\nSome **bold** text\n\n```\ncode\n```\n\n| a | b |\n| - | - |\n| 1 | 2 |" };
            Window window = new() { Width = 400, Height = 400, Content = view };
            window.Show();
            List<SelectableTextBlock> blocks = [.. view.GetVisualDescendants().OfType<SelectableTextBlock>()];
            window.Close();
            return (blocks.Count(block => block is not ScrollSafeTextBlock), blocks.Count(block => block is ScrollSafeTextBlock));
        });

        Assert.Equal(0, plain);
        Assert.True(safe >= 4);
    }

    [Theory]
    [InlineData(Avalonia.Input.PointerType.Touch, 1, false, false, false, "")]
    [InlineData(Avalonia.Input.PointerType.Touch, 1, true, false, true, "some")]
    [InlineData(Avalonia.Input.PointerType.Touch, 1, true, true, false, "")]
    [InlineData(Avalonia.Input.PointerType.Touch, 2, false, false, false, "")]
    [InlineData(Avalonia.Input.PointerType.Touch, 3, false, false, false, "")]
    [InlineData(Avalonia.Input.PointerType.Touch, 2, true, false, true, "some")]
    [InlineData(Avalonia.Input.PointerType.Mouse, 1, false, false, true, "")]
    public async Task ScrollSafeTextBlock_SelectsOnAMouseOrATouchHeldStillButNotATouchThatIsTappedRepeatedlyOrScrolls(Avalonia.Input.PointerType type, int clicks, bool waits, bool moves, bool selects, string word)
    {
        (bool captured, string selected) = await fixture.Run(() =>
        {
            ScrollSafeTextBlock block = new() { Text = "some text to select", Width = 200, HoldDelay = TimeSpan.FromMilliseconds(30) };
            Window window = new() { Width = 300, Height = 100, Content = block };
            window.Show();
            Avalonia.Input.Pointer pointer = new(Avalonia.Input.Pointer.GetNextFreeId(), type, true);
            Avalonia.Input.PointerPointProperties properties = new(type == Avalonia.Input.PointerType.Mouse ? Avalonia.Input.RawInputModifiers.LeftMouseButton : Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PointerUpdateKind.LeftButtonPressed);
            block.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(block, pointer, window, new Avalonia.Point(5, 5), 0, properties, Avalonia.Input.KeyModifiers.None, clicks) { RoutedEvent = Avalonia.Input.InputElement.PointerPressedEvent });

            if (moves)
            {
                block.RaiseEvent(new Avalonia.Input.PointerEventArgs(Avalonia.Input.InputElement.PointerMovedEvent, block, pointer, window, new Avalonia.Point(5, 40), 1, properties, Avalonia.Input.KeyModifiers.None));
            }

            if (waits)
            {
                Thread.Sleep(150);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }

            bool captured = pointer.Captured == block;
            string selected = block.SelectedText;
            window.Close();
            return (captured, selected);
        });

        Assert.Equal(selects, captured);
        Assert.Equal(word, selected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScrollSafeTextBlock_ATouchThatDragsOverTextThePlatformCapturedForItDoesNotSelect(bool released)
    {
        string selected = await fixture.Run(() =>
        {
            ScrollSafeTextBlock block = new() { Text = "some text\nto drag over\nand more text", Background = Avalonia.Media.Brushes.Transparent };
            Window window = new() { Width = 300, Height = 200, Content = block };
            window.Show();
            Avalonia.Input.PointerPointProperties properties = new(Avalonia.Input.RawInputModifiers.LeftMouseButton, Avalonia.Input.PointerUpdateKind.LeftButtonPressed);
            Avalonia.Input.Pointer pointer = new(Avalonia.Input.Pointer.GetNextFreeId(), Avalonia.Input.PointerType.Touch, true);
            block.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(block, pointer, window, new Avalonia.Point(5, 5), 0, properties, Avalonia.Input.KeyModifiers.None, 1) { RoutedEvent = Avalonia.Input.InputElement.PointerPressedEvent });
            pointer.Capture(block);

            for (int y = 5; y < 50; y += 10)
            {
                block.RaiseEvent(new Avalonia.Input.PointerEventArgs(Avalonia.Input.InputElement.PointerMovedEvent, block, pointer, window, new Avalonia.Point(60, y), 1, properties, Avalonia.Input.KeyModifiers.None));
            }

            if (released)
            {
                block.RaiseEvent(new Avalonia.Input.PointerReleasedEventArgs(block, pointer, window, new Avalonia.Point(60, 50), 2, properties, Avalonia.Input.KeyModifiers.None, Avalonia.Input.MouseButton.Left) { RoutedEvent = Avalonia.Input.InputElement.PointerReleasedEvent });
            }

            string selected = block.SelectedText;
            window.Close();
            return selected;
        });

        Assert.Equal(string.Empty, selected);
    }

    [Fact]
    public async Task ScrollSafeTextBlock_ATapElsewhereDropsTheSelectionAHoldMadeButTouchingDownDoesNot()
    {
        (string held, string touched, string after) = await fixture.Run(() =>
        {
            ScrollSafeTextBlock first = new() { Text = "some text to select", HoldDelay = TimeSpan.FromMilliseconds(30) };
            ScrollSafeTextBlock second = new() { Text = "other text", HoldDelay = TimeSpan.FromMilliseconds(30) };
            Window window = new() { Width = 300, Height = 100, Content = new StackPanel { Children = { first, second } } };
            window.Show();
            Avalonia.Input.PointerPointProperties properties = new(Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PointerUpdateKind.LeftButtonPressed);
            Avalonia.Input.Pointer pointer = new(Avalonia.Input.Pointer.GetNextFreeId(), Avalonia.Input.PointerType.Touch, true);
            first.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(first, pointer, window, new Avalonia.Point(5, 5), 0, properties, Avalonia.Input.KeyModifiers.None, 1) { RoutedEvent = Avalonia.Input.InputElement.PointerPressedEvent });
            Thread.Sleep(150);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            string held = first.SelectedText;
            Avalonia.Input.Pointer other = new(Avalonia.Input.Pointer.GetNextFreeId(), Avalonia.Input.PointerType.Touch, true);
            second.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(second, other, window, new Avalonia.Point(5, 25), 0, properties, Avalonia.Input.KeyModifiers.None, 1) { RoutedEvent = Avalonia.Input.InputElement.PointerPressedEvent });
            string touched = first.SelectedText;
            second.RaiseEvent(new Avalonia.Input.PointerReleasedEventArgs(second, other, window, new Avalonia.Point(5, 25), 1, properties, Avalonia.Input.KeyModifiers.None, Avalonia.Input.MouseButton.Left) { RoutedEvent = Avalonia.Input.InputElement.PointerReleasedEvent });
            string after = first.SelectedText;
            window.Close();
            return (held, touched, after);
        });

        Assert.Equal(("some", "some"), (held, touched));
        Assert.Equal(string.Empty, after);
    }

    [Theory]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, false, true)]
    public async Task HomeView_LongTapRunsAScriptOnMobileButNotATapOrAMovingFinger(bool move, bool wait, bool runs, bool previews)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetScripts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new ScriptRuns { Runs = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.ListFiles(workspace.Id, string.Empty, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [new FileEntry { Name = "a.cs", Path = "a.cs", IsFolder = false }] });
        connection.Setup(x => x.ReadFile(workspace.Id, "a.cs", It.IsAny<CancellationToken>())).ReturnsAsync(new FileContent { Path = "a.cs", Text = "x" });

        (List<string> requested, string? previewed) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            model.Active!.Files.Start().GetAwaiter().GetResult();
            model.Active.ShowFilesCommand.Execute(null);
            List<string> requested = [];
            model.Active.Files.ScriptRequested += requested.Add;
            HomeView view = new() { DataContext = model, FileHoldDelay = TimeSpan.FromMilliseconds(30) };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            TextBlock name = window.GetVisualDescendants().OfType<TextBlock>().First(block => block.Text == "a.cs" && block.IsEffectivelyVisible);
            Avalonia.Input.PointerPointProperties properties = new(Avalonia.Input.RawInputModifiers.LeftMouseButton, Avalonia.Input.PointerUpdateKind.LeftButtonPressed);
            Avalonia.Input.Pointer pointer = new(Avalonia.Input.Pointer.GetNextFreeId(), Avalonia.Input.PointerType.Touch, true);
            Avalonia.Point point = Avalonia.VisualExtensions.TranslatePoint(name, new Avalonia.Point(2, 2), window)!.Value;
            name.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(name, pointer, window, point, 0, properties, Avalonia.Input.KeyModifiers.None, 1) { RoutedEvent = Avalonia.Input.InputElement.PointerPressedEvent });

            if (move)
            {
                name.RaiseEvent(new Avalonia.Input.PointerEventArgs(Avalonia.Input.InputElement.PointerMovedEvent, name, pointer, window, new Avalonia.Point(point.X, point.Y + 40), 1, properties, Avalonia.Input.KeyModifiers.None));
            }

            if (wait)
            {
                for (int i = 0; i < 5; i++)
                {
                    Thread.Sleep(100);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                }
            }

            name.RaiseEvent(new Avalonia.Input.PointerReleasedEventArgs(name, pointer, window, point, 1, properties, Avalonia.Input.KeyModifiers.None, Avalonia.Input.MouseButton.Left) { RoutedEvent = Avalonia.Input.InputElement.PointerReleasedEvent });
            string? previewed = model.Active.Files.Preview?.Path;
            window.Close();
            return (requested, previewed);
        });

        Assert.Equal(runs, requested.Contains("a.cs"));
        Assert.Equal(previews, previewed is not null);
    }

    [Fact]
    public async Task HomeView_ShowsBackAndForwardButtonsLeftOfTheFileBarThatStepThroughTheFilesOpened()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetScripts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new ScriptRuns { Runs = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.ListFiles(workspace.Id, string.Empty, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [new FileEntry { Name = "a.cs", Path = "a.cs", IsFolder = false }, new FileEntry { Name = "b.cs", Path = "b.cs", IsFolder = false }] });
        connection.Setup(x => x.ReadFile(workspace.Id, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, string path, CancellationToken _) => new FileContent { Path = path, Text = "x" });

        (bool[] shownBefore, bool[] atTwo, string? afterBack, bool inOrder) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            model.Active!.Files.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1400, Height = 800, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            TouchButton? Find(string tip) => window.GetVisualDescendants().OfType<TouchButton>().FirstOrDefault(button => ToolTip.GetTip(button)?.ToString() == tip && button.IsEffectivelyVisible);
            bool[] shownBefore = [Find("Back") is not null, Find("Forward") is not null];
            model.Active.Files.Choose(model.Active.Files.Nodes.Single(node => node.Path == "a.cs")).GetAwaiter().GetResult();
            model.Active.Files.Choose(model.Active.Files.Nodes.Single(node => node.Path == "b.cs")).GetAwaiter().GetResult();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool[] atTwo = [Find("Back")!.IsEffectivelyEnabled, Find("Forward")!.IsEffectivelyEnabled];
            Find("Back")!.Command!.Execute(null);

            for (int attempt = 0; attempt < 100 && model.Active.Files.Preview?.Path != "a.cs"; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            string? afterBack = model.Active.Files.Preview?.Path;
            double X(TouchButton button) => Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(), window)!.Value.X;
            bool inOrder = X(Find("Back")!) < X(Find("Forward")!) && X(Find("Forward")!) < X(Find("Close")!);
            window.Close();
            return (shownBefore, atTwo, afterBack, inOrder);
        });

        Assert.Equal([false, false], shownBefore);
        Assert.Equal([true, false], atTwo);
        Assert.Equal("a.cs", afterBack);
        Assert.True(inOrder);
    }

    [Fact]
    public async Task HomeView_GitPromptFocusesItsBoxEscapeCancelsAndEnterSubmits()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetScripts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new ScriptRuns { Runs = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main", Commit = "abc1234", Message = "base", HasIdentity = true, HasChanges = true });
        connection.Setup(x => x.GetGitChanges(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetWorkspaceState(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(WorkspaceState.Ready);

        (bool focused, bool capitalizes, GitPrompt afterEscape, bool urlCapitalizes, string submitted) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            model.Active!.Git.Refresh().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            GitViewModel git = model.Active.Git;
            git.CommitCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            TextBox box = window.GetVisualDescendants().OfType<TextBox>().First(item => item.Name == "PromptInput");
            bool focused = box.IsFocused;
            bool capitalizes = Avalonia.Input.TextInput.TextInputOptions.GetAutoCapitalization(box);
            window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
            GitPrompt afterEscape = git.Prompt;
            git.RemoteCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool urlCapitalizes = Avalonia.Input.TextInput.TextInputOptions.GetAutoCapitalization(box);
            window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
            git.CommitCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            git.PromptText = "my message";
            window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.Close();
            return (focused, capitalizes, afterEscape, urlCapitalizes, "my message");
        });
        await Task.Delay(100);

        Assert.True(focused);
        Assert.True(capitalizes);
        Assert.Equal(GitPrompt.None, afterEscape);
        Assert.False(urlCapitalizes);
        connection.Verify(x => x.GitCommit(workspace.Id, submitted, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HomeView_MessageBoxShowsStopAndCancelBesideSavedPromptsWhileWorkRunsAndAsksFirst()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetScripts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new ScriptRuns { Runs = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        connection.Setup(x => x.GetWorkspaceState(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(WorkspaceState.Ready);

        (string[] ready, string[] working, bool[] enabled, bool typing, bool asking, string dismiss, bool askedAndNothingSent) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            string[] Shown() => [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Command == model.Active?.SubmitCommand ? "send" : button.Name == "SavedPromptsButton" ? "prompts" : button.Command == model.BeginStopCommand ? "stop" : string.Empty).Where(name => name.Length > 0)];
            string[] ready = Shown();
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = true });
            string[] working = Shown();
            bool[] enabled = [model.BeginStopCommand.CanExecute(null)];
            model.Active!.Chat.Input = "one more thing";
            bool typing = Shown().Contains("send");
            model.Active.Chat.Input = string.Empty;
            model.BeginStopCommand.Execute(null);
            bool asking = model.IsStoppingWork;
            string dismiss = model.CancelEditText;
            model.CancelEditCommand.Execute(null);
            window.Close();
            return (ready, working, enabled, typing, asking, dismiss, !model.IsEditing);
        });

        Assert.Equal(["prompts"], ready);
        Assert.Equal(["prompts", "stop"], working);
        Assert.Equal([true], enabled);
        Assert.True(typing);
        Assert.True(asking);
        Assert.Equal("Keep Working", dismiss);
        Assert.True(askedAndNothingSent);
        connection.Verify(x => x.StopWorkspace(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HomeView_TabsLayoutHasNoWindowControlsButAScriptTab()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetScripts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new ScriptRuns { Runs = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });

        (string[] labels, int controls) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            string[] labels = [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("tab") && button.IsEffectivelyVisible).Select(button => button.Content?.ToString() ?? string.Empty)];
            int controls = window.GetVisualDescendants().OfType<WindowControlsView>().Count(item => item.IsEffectivelyVisible);
            window.Close();
            return (labels, controls);
        });

        Assert.Equal(["Chat", "Files", "Script", "Activity"], labels);
        Assert.Equal(0, controls);
    }

    [Theory]
    [InlineData(false, "1\n2\n3")]
    [InlineData(true, "1\n2\n\n\n3")]
    public async Task SyntaxView_NumbersLogicalLinesAndLeavesWrappedContinuationsBlank(bool wrap, string expected)
    {
        string longLine = string.Join(' ', Enumerable.Repeat("word", 40));

        string numbers = await fixture.Run(() =>
        {
            SyntaxView view = new() { Wrap = wrap, File = new FileContent { Path = "notes.txt", Text = $"short\n{longLine}\nlast" } };
            Window window = new() { Width = 400, Height = 600, Content = new ScrollViewer { Content = view } };
            window.Show();
            window.UpdateLayout();
            string result = view.GetVisualDescendants().OfType<TextBlock>().First(block => block is not SelectableTextBlock).Text ?? string.Empty;
            window.Close();
            return result;
        });

        string[] lines = numbers.Split('\n');
        Assert.Equal(expected.Split('\n').Where(line => line.Length > 0), lines.Where(line => line.Length > 0));

        if (wrap)
        {
            Assert.True(lines.Length > 3);
        }
    }

    [Fact]
    public async Task MainView_ShowsScreenForCurrentViewModel()
    {
        Mock<IAppInfo> info = new();
        info.SetupGet(x => x.Name).Returns("Auto Remote");
        info.SetupGet(x => x.Version).Returns("1.0.0");
        Mock<ISettingsStore> store = new();
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync((ConnectionSettings?)null);
        MainViewModel model = new(info.Object, new Mock<IServerConnection.IFactory>().Object, store.Object);

        Assert.True(await fixture.Run(() =>
        {
            model.Start().GetAwaiter().GetResult();
            return Shows<ConnectView>(new MainView(), model);
        }));
    }

    [Fact]
    public async Task MainView_RedrawBuildsTheScreenAgainAndKeepsFollowingTheViewModel()
    {
        Mock<IAppInfo> info = new();
        info.SetupGet(x => x.Name).Returns("Auto Remote");
        info.SetupGet(x => x.Version).Returns("1.0.0");
        Mock<ISettingsStore> store = new();
        store.Setup(x => x.Load(It.IsAny<CancellationToken>())).ReturnsAsync(new ConnectionSettings { Host = "box", Port = 5, AccessKey = "k" });
        Mock<IServerConnection.IFactory> factory = new();
        factory.Setup(x => x.Connect(It.IsAny<ConnectionSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new UnauthorizedAccessException("rejected"));
        MainViewModel model = new(info.Object, factory.Object, store.Object);

        (bool rebuilt, bool sameTexts, bool stillBound) = await fixture.Run(() =>
        {
            model.Start().GetAwaiter().GetResult();
            MainView view = new() { DataContext = model };
            Window window = new() { Width = 390, Height = 800, Content = view };
            window.Show();
            OfflineView before = window.GetVisualDescendants().OfType<OfflineView>().Single();
            string[] textsBefore = [.. before.GetVisualDescendants().OfType<TouchButton>().Select(button => $"{button.Content}")];

            view.Redraw();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            OfflineView after = window.GetVisualDescendants().OfType<OfflineView>().Single();
            string[] textsAfter = [.. after.GetVisualDescendants().OfType<TouchButton>().Select(button => $"{button.Content}")];
            bool rebuilt = !ReferenceEquals(before, after);
            window.Close();
            return (rebuilt, textsBefore.SequenceEqual(textsAfter), model.Current is OfflineViewModel);
        });

        Assert.True(rebuilt);
        Assert.True(sameTexts);
        Assert.True(stillBound);
    }

    [Theory]
    [InlineData(ClientLayout.Tabs, 390, false, "")]
    [InlineData(ClientLayout.Tabs, 390, true, "")]
    [InlineData(ClientLayout.Tabs, 390, false, "typed")]
    [InlineData(ClientLayout.Panels, 1280, false, "")]
    [InlineData(ClientLayout.Panels, 1280, true, "")]
    public async Task HomeView_EveryIconIsCenteredBothWaysInItsButton(ClientLayout layout, int width, bool working, string typed)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [], Working = working });
        connection.Setup(x => x.GetScripts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new ScriptRuns { Runs = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        connection.Setup(x => x.GetWorkspaceState(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(working ? WorkspaceState.Working : WorkspaceState.Ready);
        connection.Setup(x => x.ListFiles(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [new FileEntry { Name = "a.txt", Path = "a.txt", IsFolder = false, Size = 1 }] });

        (List<string> off, int checkedIcons) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, layout);
            model.Start().GetAwaiter().GetResult();
            model.Active!.Chat.Input = typed;
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = width, Height = 900, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            List<string> off = [];
            int count = 0;

            foreach (Button button in window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible))
            {
                if (button.Content is not Avalonia.Controls.Shapes.Path path || path.RenderedGeometry is not { } rendered)
                {
                    continue;
                }

                count++;
                Avalonia.Point origin = Avalonia.VisualExtensions.TranslatePoint(path, new Avalonia.Point(0, 0), button)!.Value;
                double x = origin.X + rendered.Bounds.Center.X - button.Bounds.Width / 2;
                double y = origin.Y + rendered.Bounds.Center.Y - button.Bounds.Height / 2;

                if (Math.Abs(x) > 0.75 || Math.Abs(y) > 0.75)
                {
                    off.Add($"{ToolTip.GetTip(button) ?? button.Command?.GetType().Name} off by ({x:0.0}, {y:0.0}), icon {path.Bounds} align {path.HorizontalAlignment}/{path.VerticalAlignment} rendered {rendered.Bounds} origin {origin} in {button.Bounds.Width}x{button.Bounds.Height}");
                }
            }

            window.Close();
            return (off, count);
        });

        Assert.True(checkedIcons >= 3, $"only {checkedIcons} icon buttons were found");
        Assert.True(off.Count == 0, string.Join("\n", off));
    }

    [Fact]
    public async Task EnvironmentView_OffersTheManualUpdateCheckOnlyWithAnUpdateSystemAndTheUpdateButtonWhenOneIsAvailable()
    {
        connection.SetupGet(x => x.ServerVersion).Returns("1.0.0");
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment());
        Mock<IAppInfo> info = new();
        info.SetupGet(x => x.Version).Returns("1.0.0");
        Mock<IReleaseFeed> feed = new();
        feed.Setup(x => x.Latest(It.IsAny<CancellationToken>())).ReturnsAsync(new ReleaseInfo { Version = new AppVersion { Major = 1, Minor = 4, Patch = 0 }, Assets = [] });

        (string[] without, string[] before, string[] after, bool dialog) = await fixture.Run(() =>
        {
            string[] Buttons(Window window) => [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Content?.ToString() ?? string.Empty).Where(text => text is "Check for Updates" or "Update")];
            Window plain = new() { Width = 700, Height = 900, Content = new EnvironmentView { DataContext = new EnvironmentViewModel(connection.Object) } };
            plain.Show();
            Expand(plain);
            string[] without = Buttons(plain);
            plain.Close();

            using UpdateViewModel update = new(info.Object, connection.Object, feed.Object, null);
            Window window = new() { Width = 700, Height = 900, Content = new EnvironmentView { DataContext = new EnvironmentViewModel(connection.Object, update) } };
            window.Show();
            Expand(window);
            string[] before = Buttons(window);
            update.CheckCommand.Execute(null);

            for (int attempt = 0; attempt < 200 && update.CheckResult is null or "Checking..."; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            string[] after = Buttons(window);
            window.GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible && button.Content?.ToString() == "Update").Command!.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool dialog = window.GetVisualDescendants().OfType<UpdateDialogView>().Any(item => item.IsEffectivelyVisible);
            window.Close();
            return (without, before, after, dialog);
        });

        Assert.Empty(without);
        Assert.Equal(["Check for Updates"], before);
        Assert.Equal(["Check for Updates", "Update"], after);
        Assert.True(dialog);
    }

    [Fact]
    public async Task HomeView_SidebarHasTheGearAtTheTopOnlyThreeMatchingTitleCaseButtonsBelowNoAddButtonsAndNoWorkspaceMoveButtons()
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "Work" };
        WorkspaceInfo inGroup = new() { Id = Guid.NewGuid(), Folder = "/work/a", GroupId = group.Id };
        WorkspaceInfo loose = new() { Id = Guid.NewGuid(), Folder = "/work/b" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [group], Workspaces = [inGroup, loose] });
        connection.SetupGet(x => x.ServerVersion).Returns("1.0.0");

        (bool gearAtTop, bool gearPlain, string[] bottom, bool bottomAlike, string[] groupButtons, string[] workspaceButtons, bool updateButton, bool cloneButton) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            model.SelectedEntry = model.Entries.First(entry => entry.Group == group);
            model.IsDrawerOpen = true;
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            List<Button> buttons = [.. window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible)];
            Button gear = buttons.Single(button => ToolTip.GetTip(button)?.ToString() == "AI environment settings");
            Avalonia.Point gearAt = Avalonia.VisualExtensions.TranslatePoint(gear, new Avalonia.Point(0, 0), window)!.Value;
            bool gearAtTop = gearAt.Y < 60 && gearAt.X > 200 && gearAt.X < 340;
            bool gearPlain = gear.Classes.Contains("flat") && !gear.Classes.Contains("primary");
            Button[] bottom = [.. new[] { "New Workspace", "New Group", "Change Server" }.Select(text => buttons.Single(button => button.Content?.ToString() == text))];
            bool bottomAlike = bottom.All(button => button.Classes.SequenceEqual(bottom[0].Classes) && button.HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Stretch) && !bottom.Any(button => button.Classes.Contains("primary"));
            DrawerEntry groupEntry = model.Entries.First(entry => entry.Group == group);
            ListBoxItem groupRow = window.GetVisualDescendants().OfType<ListBoxItem>().Single(row => ReferenceEquals(row.DataContext, groupEntry));
            string[] groupButtons = [.. groupRow.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Content?.ToString() ?? string.Empty)];
            DrawerEntry looseEntry = model.Entries.First(entry => entry.Workspace == loose);
            ListBoxItem looseRow = window.GetVisualDescendants().OfType<ListBoxItem>().Single(row => ReferenceEquals(row.DataContext, looseEntry));
            string[] workspaceButtons = [.. looseRow.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => button.Content?.ToString() ?? string.Empty)];
            bool updateButton = buttons.Any(button => ToolTip.GetTip(button)?.ToString() == "Update available" && button.Bounds.Width > 0 && Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(0, 0), window)!.Value.X < 340);
            bool cloneButton = buttons.Any(button => button.Content?.ToString() == "Clone Workspace");
            window.Close();
            return (gearAtTop, gearPlain, bottom.Select(button => button.Content!.ToString()!).ToArray(), bottomAlike, groupButtons, workspaceButtons, updateButton, cloneButton);
        });

        Assert.True(gearAtTop);
        Assert.True(gearPlain);
        Assert.Equal(["New Workspace", "New Group", "Change Server"], bottom);
        Assert.False(cloneButton);
        Assert.True(bottomAlike);
        Assert.Empty(groupButtons);
        Assert.Empty(workspaceButtons);
        Assert.False(updateButton);
    }

    [Fact]
    public async Task HomeView_HighlightsWorkingWorkspacesAndKeepsTheFocusedOneSelectedAsItMovesToTheTop()
    {
        WorkspaceInfo first = new() { Id = Guid.NewGuid(), Folder = "/work/a", LastUpdated = DateTimeOffset.UtcNow };
        WorkspaceInfo second = new() { Id = Guid.NewGuid(), Folder = "/work/b", LastUpdated = DateTimeOffset.UtcNow.AddHours(-1) };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [first, second] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        List<(string Rows, string? Selected, string Fill)> seen = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(second.Id).GetAwaiter().GetResult();
            model.IsDrawerOpen = true;
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            List<(string, string?, string)> snapshots = [];

            void Look()
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                ListBox list = view.FindControl<ListBox>("DrawerList")!;
                List<ListBoxItem> rows = [.. list.GetRealizedContainers().Cast<ListBoxItem>().OrderBy(row => row.Bounds.Y)];
                string text = string.Join(",", rows.Select(row => $"{((DrawerEntry)row.DataContext!).Text}{(row.Classes.Contains("working") ? "*" : string.Empty)}"));
                string fill = string.Join(",", rows.Select(row => row.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(presenter => presenter.Name == "PART_ContentPresenter").Background is Avalonia.Media.ISolidColorBrush brush ? brush.Color.ToString() : "none"));
                snapshots.Add((text, (rows.SingleOrDefault(row => row.IsSelected)?.DataContext as DrawerEntry)?.Text, fill));
            }

            void State(WorkspaceInfo workspace, WorkspaceState state) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = workspace.Id, State = state });

            Look();
            State(second, WorkspaceState.Working);
            Look();
            State(first, WorkspaceState.Managing);
            Look();
            State(second, WorkspaceState.Ready);
            Look();
            State(first, WorkspaceState.Ready);
            Look();
            window.Close();
            return snapshots;
        });

        Assert.Equal(["a,b", "b*,a", "a*,b*", "a*,b", "a,b"], seen.Select(snapshot => snapshot.Rows));
        Assert.All(seen, snapshot => Assert.Equal("b", snapshot.Selected));
        Assert.Equal("#ff007acc,none", seen[3].Fill.Replace("Transparent", "none").Replace("#ff094771", "none"));
    }

    [Fact]
    public async Task HomeView_KeepsTheScrollPositionAndTheSelectionWhileOtherWorkspacesStartAndStopWorking()
    {
        WorkspaceInfo[] many = [.. Enumerable.Range(10, 40).Select(number => new WorkspaceInfo { Id = Guid.NewGuid(), Folder = $"/work/w{number}" })];
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = many });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        List<(double Offset, string? Selected, string First)> seen = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(many[2].Id).GetAwaiter().GetResult();
            model.IsDrawerOpen = true;
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 600, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            ListBox list = view.FindControl<ListBox>("DrawerList")!;
            ScrollViewer scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            scroller.Offset = new Avalonia.Vector(0, 600);
            List<(double, string?, string)> snapshots = [];

            void Look()
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                snapshots.Add((scroller.Offset.Y, (list.SelectedItem as DrawerEntry)?.Text, model.Entries[0].Text));
            }

            void State(int index, WorkspaceState state) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = many[index].Id, State = state });

            Look();
            State(30, WorkspaceState.Working);
            Look();
            State(1, WorkspaceState.Working);
            Look();
            State(30, WorkspaceState.Ready);
            Look();
            State(1, WorkspaceState.Ready);
            Look();
            window.Close();
            return snapshots;
        });

        Assert.Equal(["w10", "w40", "w11", "w11", "w10"], seen.Select(snapshot => snapshot.First));
        Assert.All(seen, snapshot => Assert.Equal("w12", snapshot.Selected));
        Assert.All(seen, snapshot => Assert.Equal(seen[0].Offset, snapshot.Offset));
        Assert.True(seen[0].Offset > 0);
    }

    [Fact]
    public async Task HomeView_OpeningTheSidebarAfterTheFocusMovedShowsTheFocusedWorkspace()
    {
        WorkspaceInfo[] many = [.. Enumerable.Range(10, 40).Select(number => new WorkspaceInfo { Id = Guid.NewGuid(), Folder = $"/work/w{number}" })];
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = many });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        (double top, double height, double kept) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(many[0].Id).GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 600, Content = view };
            window.Show();

            void Settle()
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }

            Settle();
            model.Selected = many[35];
            Settle();
            model.IsDrawerOpen = true;
            Settle();
            ListBox list = view.FindControl<ListBox>("DrawerList")!;
            Control row = list.ContainerFromItem(model.SelectedEntry!)!;
            double top = Avalonia.VisualExtensions.TranslatePoint(row, new Avalonia.Point(0, 0), list)!.Value.Y;
            ScrollViewer scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            scroller.Offset = new Avalonia.Vector(0, 0);
            model.IsDrawerOpen = false;
            Settle();
            model.IsDrawerOpen = true;
            Settle();
            (double, double, double) result = (top, list.Bounds.Height, scroller.Offset.Y);
            window.Close();
            return result;
        });

        Assert.InRange(top, 0, height - 20);
        Assert.Equal(0, kept);
    }

    [Fact]
    public async Task HomeView_HighlightsAClosedGroupOnlyWhileAWorkspaceInsideItIsWorking()
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "Team" };
        WorkspaceInfo inGroup = new() { Id = Guid.NewGuid(), Folder = "/work/beta", GroupId = group.Id };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [group], Workspaces = [inGroup] });

        List<(bool Marked, string Fill, string Text)> seen = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(focusFirst: false).GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 700, Content = view };
            window.Show();
            model.IsDrawerOpen = true;
            List<(bool, string, string)> snapshots = [];

            foreach (WorkspaceState state in new[] { WorkspaceState.Ready, WorkspaceState.Working, WorkspaceState.Ready })
            {
                connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = inGroup.Id, State = state });
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                ListBoxItem row = (ListBoxItem)view.FindControl<ListBox>("DrawerList")!.ContainerFromIndex(0)!;
                Avalonia.Media.IBrush? fill = row.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(presenter => presenter.Name == "PART_ContentPresenter").Background;
                TextBlock name = row.GetVisualDescendants().OfType<TextBlock>().First(block => block.IsEffectivelyVisible && block.Text == "▸ Team");
                snapshots.Add((row.Classes.Contains("working"), (fill as Avalonia.Media.ISolidColorBrush)?.Color.ToString() ?? "none", (name.Foreground as Avalonia.Media.ISolidColorBrush)?.Color.ToString() ?? "none"));
            }

            window.Close();
            return snapshots;
        });

        Assert.Equal([false, true, false], seen.Select(snapshot => snapshot.Marked));
        Assert.Equal("#ff007acc", seen[1].Fill);
        Assert.NotEqual("#ff007acc", seen[2].Fill);
        Assert.Equal(("White", seen[0].Text), (seen[1].Text, seen[2].Text));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HomeView_EveryTapOnAGroupTogglesItAndLeavesTheFocusedWorkspaceSelected(bool focused)
    {
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "Team" };
        WorkspaceInfo inGroup = new() { Id = Guid.NewGuid(), Folder = "/work/beta", GroupId = group.Id };
        WorkspaceInfo loose = new() { Id = Guid.NewGuid(), Folder = "/work/delta" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [group], Workspaces = [inGroup, loose] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        List<(string Rows, string? Selected)> seen = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start(focused ? loose.Id : null, focusFirst: false).GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 700, Content = view };
            window.Show();
            model.IsDrawerOpen = true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            ListBox list = view.FindControl<ListBox>("DrawerList")!;
            List<(string, string?)> snapshots = [];

            for (int tap = 0; tap < 3; tap++)
            {
                Control row = list.ContainerFromIndex(0)!;
                Avalonia.Point at = Avalonia.VisualExtensions.TranslatePoint(row, new Avalonia.Point(30, row.Bounds.Height / 2), window)!.Value;
                window.MouseDown(at, Avalonia.Input.MouseButton.Left);
                window.MouseUp(at, Avalonia.Input.MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                snapshots.Add((string.Join(",", list.GetRealizedContainers().Cast<ListBoxItem>().OrderBy(item => item.Bounds.Y).Select(item => ((DrawerEntry)item.DataContext!).Text)), (list.SelectedItem as DrawerEntry)?.Text));
            }

            window.Close();
            return snapshots;
        });

        Assert.Equal(["▾ Team,beta,delta", "▸ Team,delta", "▾ Team,beta,delta"], seen.Select(snapshot => snapshot.Rows));
        Assert.All(seen, snapshot => Assert.Equal(focused ? "delta" : null, snapshot.Selected));
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task Drawer_ShowsCompletedAndRunningWorkspacesInSectionsOfTheirOwnEachOnlyWhileItHasOne(int width)
    {
        WorkspaceInfo working = new() { Id = Guid.NewGuid(), Folder = "/work/still-working" };
        WorkspaceInfo done = new() { Id = Guid.NewGuid(), Folder = "/work/a-finished-workspace-with-a-rather-long-name" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [working, done], Busy = [working.Id], Finished = [new FinishedWorkspace { WorkspaceId = done.Id, At = DateTimeOffset.UtcNow }] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        (string[] both, string[] rows, string[] problems, bool above, string opened, string stopped, string none) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            screen.Settle();
            DockPanel top = screen.Named<DockPanel>("TopSections");
            DockPanel completedSection = screen.Named<DockPanel>("CompletedSection");
            DockPanel runningSection = screen.Named<DockPanel>("RunningSection");
            TouchButton[] Rows(string list) => [.. screen.Named<ItemsControl>(list).GetVisualDescendants().OfType<TouchButton>().Where(row => row.IsEffectivelyVisible)];
            string Fill(TouchButton button) => (button.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(presenter => presenter.Name == "PART_ContentPresenter").Background as Avalonia.Media.ISolidColorBrush)?.Color.ToString() ?? "none";
            string Looks(TouchButton row) => $"{Fill(row)}|{row.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(mark => mark.Name == "FinishedMark" && mark.IsEffectivelyVisible)}|{row.GetVisualDescendants().OfType<TextBlock>().Any(block => block.IsEffectivelyVisible && block.Text?.StartsWith("Completed - ", StringComparison.Ordinal) == true)}";
            string Shown() => $"{(completedSection.IsEffectivelyVisible ? $"Completed {Rows("CompletedList").Length}" : "-")}|{(runningSection.IsEffectivelyVisible ? $"Running {Rows("RunningList").Length}" : "-")}|{top.IsEffectivelyVisible}";
            double Top(Control control) => Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(), screen.Window)!.Value.Y;

            string[] both = [screen.Named<TextBlock>("CompletedTitle").Text!, screen.Named<TextBlock>("RunningTitle").Text!, Shown()];
            string[] rows = [.. Rows("CompletedList").Concat(Rows("RunningList")).Select(Looks)];
            string[] problems = screen.Misplaced(top);
            bool above = Top(completedSection) + completedSection.Bounds.Height <= Top(runningSection) + 0.5;

            TouchButton finished = Rows("CompletedList")[0];
            Avalonia.Point at = Avalonia.VisualExtensions.TranslatePoint(finished, new Avalonia.Point(40, finished.Bounds.Height / 2), screen.Window)!.Value;
            screen.Window.MouseDown(at, Avalonia.Input.MouseButton.Left);
            screen.Window.MouseUp(at, Avalonia.Input.MouseButton.Left);
            screen.Settle();
            bool focused = screen.Model.Selected?.Id == done.Id;
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            string opened = $"{Shown()}|{focused}";

            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = working.Id, State = WorkspaceState.Ready });
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.FinishedChanged, WorkspaceId = working.Id, Time = DateTimeOffset.UtcNow });
            screen.Settle();
            string stopped = Shown();

            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.FinishedChanged, WorkspaceId = working.Id });
            screen.Settle();
            return (both, rows, problems, above, opened, stopped, Shown());
        });

        Assert.Equal(["Completed", "Running", "Completed 1|Running 1|True"], both);
        Assert.Equal(["#ff2e7d32|True|True", "#ff007acc|False|False"], rows);
        Assert.Empty(problems);
        Assert.True(above);
        Assert.Equal("-|Running 1|True|True", opened);
        Assert.Equal("Completed 1|-|True", stopped);
        Assert.Equal("-|-|False", none);
        connection.Verify(x => x.MarkOpened(done.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task Drawer_ShowsAFewRunningWorkspacesWhole(int width)
    {
        WorkspaceInfo[] working = [new() { Id = Guid.NewGuid(), Folder = "/work/one" }, new() { Id = Guid.NewGuid(), Folder = "/work/two" }];
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = working, Busy = [.. working.Select(workspace => workspace.Id)] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetResources(It.IsAny<CancellationToken>())).ReturnsAsync(new ResourceReport { Supported = true, Workspaces = [.. working.Select(workspace => new WorkspaceResources { Id = workspace.Id, Name = workspace.Name, IsWorking = true, Total = new ResourceUsage { Memory = 1024 * 1024, Cpu = 1, Processes = 1 } })] });

        (double extent, double viewport, int lines) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Window.Height = 760;
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            // Each row then has its third line, which says what its work takes.
            Wait(() => screen.Window.GetVisualDescendants().OfType<TextBlock>().Count(block => block.Name == "RunningResources" && block.IsEffectivelyVisible) == 2, 10000);
            screen.Settle();
            ScrollViewer scroller = screen.Named<ScrollViewer>("RunningScroller");
            return (scroller.Extent.Height, scroller.Viewport.Height, screen.Window.GetVisualDescendants().OfType<TextBlock>().Count(block => block.Name == "RunningResources" && block.IsEffectivelyVisible));
        });

        Assert.Equal(2, lines);
        Assert.True(extent <= viewport + 0.5, $"The two rows need {extent} and have {viewport}.");
    }

    [Theory]
    [InlineData(360, 800)]
    [InlineData(1280, 800)]
    [InlineData(1280, 560)]
    public async Task Drawer_KeepsTheRunningWorkspacesAboveTheListInASectionThatScrollsOnItsOwnWhenThereAreMany(int width, int height)
    {
        WorkspaceInfo[] working = [.. Enumerable.Range(1, 9).Select(number => new WorkspaceInfo { Id = Guid.NewGuid(), Folder = $"/work/a-workspace-with-a-rather-long-name-{number}", LastUpdated = DateTimeOffset.UtcNow.AddMinutes(-number) })];
        WorkspaceInfo resting = new() { Id = Guid.NewGuid(), Folder = "/work/resting" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [.. working, resting], Busy = [.. working.Select(workspace => workspace.Id)] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        (bool above, double share, bool scrolls, double listRoom, string looks, string[] problems, Guid? focused, bool closed, bool bar, bool gone) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Window.Height = height;
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            screen.Settle();
            Grid lists = screen.Named<Grid>("DrawerLists");
            DockPanel section = screen.Named<DockPanel>("TopSections");
            ScrollViewer scroller = screen.Named<ScrollViewer>("RunningScroller");
            ListBox list = screen.Named<ListBox>("DrawerList");
            double Top(Control control) => Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(), screen.Window)!.Value.Y;
            bool above = section.IsEffectivelyVisible && Top(section) + section.Bounds.Height <= Top(list) + 0.5;
            // The margins of the line under it count to the section.
            double share = section.Bounds.Height / lists.Bounds.Height;
            bool scrolls = scroller.Extent.Height > scroller.Viewport.Height + 1;
            double listRoom = list.Bounds.Height;
            TouchButton[] Rows() => [.. screen.Named<ItemsControl>("RunningList").GetVisualDescendants().OfType<TouchButton>()];
            Avalonia.Media.Color? Fill(TouchButton button) => (button.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(presenter => presenter.Name == "PART_ContentPresenter").Background as Avalonia.Media.ISolidColorBrush)?.Color;
            ListBoxItem busyRow = list.GetVisualDescendants().OfType<ListBoxItem>().First(item => item.Classes.Contains("working"));
            Avalonia.Media.Color? listFill = (busyRow.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(presenter => presenter.Name == "PART_ContentPresenter").Background as Avalonia.Media.ISolidColorBrush)?.Color;
            // The rows look like the working rows of the list, across the whole section.
            string looks = $"{Rows().Length}|{Fill(Rows()[1]) == listFill && listFill is not null}|{Math.Abs(Rows()[1].Bounds.Width - scroller.Viewport.Width) < 1}";
            string[] problems = screen.Misplaced(section);

            TouchButton second = Rows()[1];
            Avalonia.Point at = Avalonia.VisualExtensions.TranslatePoint(second, new Avalonia.Point(40, second.Bounds.Height / 2), screen.Window)!.Value;
            screen.Window.MouseDown(at, Avalonia.Input.MouseButton.Left);
            screen.Window.MouseUp(at, Avalonia.Input.MouseButton.Left);
            screen.Settle();
            Guid? focused = screen.Model.Selected?.Id;
            bool closed = !screen.Model.IsDrawerOpen;
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            bool bar = Rows().Select(row => row.Classes.Contains("focused")).SequenceEqual(Enumerable.Range(0, 9).Select(number => number == 1));

            foreach (WorkspaceInfo workspace in working)
            {
                connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.StateChanged, WorkspaceId = workspace.Id, State = WorkspaceState.Ready });
            }

            screen.Settle();
            bool gone = !section.IsEffectivelyVisible && Math.Abs(list.Bounds.Height - lists.Bounds.Height) < 1;
            return (above, share, scrolls, listRoom, looks, problems, focused, closed, bar, gone);
        });

        Assert.True(above);
        Assert.InRange(share, 0.4, 0.61);
        Assert.True(scrolls);
        Assert.True(listRoom > 60, $"The list below has only {listRoom}.");
        Assert.Equal("9|True|True", looks);
        Assert.Empty(problems);
        Assert.Equal((working[1].Id, true, true, true), (focused, closed, bar, gone));
    }

    [Fact]
    public async Task HomeView_TopRightIconButtonsAndTheWindowControlsAreTheSameSizeAndEvenlySpaced()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetScripts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new ScriptRuns { Runs = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        connection.Setup(x => x.GetWorkspaceState(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(WorkspaceState.Ready);
        connection.Setup(x => x.ListFiles(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [] });

        (string[] tips, double[] widths, double[] gaps, double right) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1280, Height = 900, Content = view };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Border topBar = window.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("topbar"));
            string[] wanted = ["AI usage limits", "Workspace settings", "Minimize", "Maximize", "Restore", "Close"];
            List<Button> buttons = [.. topBar.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && wanted.Contains(ToolTip.GetTip(button)?.ToString()))];
            buttons.Sort((left, right) => Avalonia.VisualExtensions.TranslatePoint(left, new Avalonia.Point(0, 0), window)!.Value.X.CompareTo(Avalonia.VisualExtensions.TranslatePoint(right, new Avalonia.Point(0, 0), window)!.Value.X));
            double[] lefts = [.. buttons.Select(button => Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(0, 0), window)!.Value.X)];
            double[] gaps = [.. lefts.Zip(buttons, (left, button) => left + button.Bounds.Width).Zip(lefts.Skip(1), (end, next) => Math.Round(next - end, 2))];
            double right = window.Width - (lefts[^1] + buttons[^1].Bounds.Width);
            window.Close();
            return (buttons.Select(button => ToolTip.GetTip(button)!.ToString()!).ToArray(), buttons.Select(button => Math.Round(button.Bounds.Width, 2)).ToArray(), gaps, right);
        });

        Assert.Equal(["AI usage limits", "Workspace settings", "Minimize", "Maximize", "Close"], tips);
        Assert.Single(widths.Distinct());
        Assert.All(gaps, gap => Assert.Equal(0, gap));
        Assert.InRange(right, 0, 16);
    }

    [Fact]
    public async Task HomeView_OffersStoredInputsWhileTheMessageBoxIsEmptyAndListsDraftsNewestFirst()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        SavedInput older = new() { Id = Guid.NewGuid(), Text = "older text", Time = DateTimeOffset.UtcNow.AddHours(-2) };
        SavedInput newer = new() { Id = Guid.NewGuid(), Text = "newer text", Time = DateTimeOffset.UtcNow.AddMinutes(-5) };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([newer, older]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });

        (bool[] empty, bool[] typed, bool listed, string[] order, bool[] closed) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            TouchButton? Find(string tip) => window.GetVisualDescendants().OfType<TouchButton>().FirstOrDefault(button => button.IsEffectivelyVisible && ToolTip.GetTip(button)?.ToString()?.StartsWith(tip, StringComparison.Ordinal) == true);
            bool Panel() => window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.IsEffectivelyVisible && block.Text == "Stored Inputs");
            bool[] empty = [Find("Stored Inputs") is not null, Panel()];

            model.Active!.Chat.ToggleStoredInputsCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            bool listed = Panel();
            string[] order = [.. window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && block.Text is "newer text" or "older text").Select(block => block.Text!)];

            model.Active.Chat.Input = "something";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool[] typed = [Find("Stored Inputs") is null, Find("Saved Prompts") is null, Panel()];
            model.Active.Chat.Input = string.Empty;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool[] closed = [Find("Stored Inputs") is not null, Panel()];
            window.Close();
            return (empty, typed, listed, order, closed);
        });

        Assert.Equal([true, false], empty);
        Assert.True(listed);
        Assert.Equal(["newer text", "older text"], order);
        Assert.Equal([true, true, false], typed);
        Assert.Equal([true, false], closed);
    }

    [Fact]
    public async Task HomeView_ShowsAScreenOfItsOwnWhileRecordingAndListsAnEntryBeingConvertedWithItsCancelButton()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        SavedInput converting = new() { Id = Guid.NewGuid(), Text = string.Empty, Time = DateTimeOffset.UtcNow, IsConverting = true };
        SavedInput failed = new() { Id = Guid.NewGuid(), Text = string.Empty, Time = DateTimeOffset.UtcNow.AddMinutes(-1), Error = "Nothing was heard." };
        SavedInput ready = new() { Id = Guid.NewGuid(), Text = "ready text", Time = DateTimeOffset.UtcNow.AddMinutes(-2) };
        Mock<IVoiceRecorder> recorder = new();
        recorder.SetupGet(x => x.SampleRate).Returns(16000);
        recorder.Setup(x => x.Start(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        recorder.Setup(x => x.Stop()).ReturnsAsync(new byte[16000 * 2]);
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.TranscribeSavedInput(workspace.Id, It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).ReturnsAsync([converting, failed, ready]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });

        (bool before, string[] recording, bool after, string[] listed) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Tabs, null, null, null, null, null, recorder.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 500, Height = 900, Content = view };
            window.Show();
            string[] Visible<T>(Func<T, string?> text) where T : Avalonia.Visual => [.. window.GetVisualDescendants().OfType<T>().Where(item => item.IsEffectivelyVisible).Select(text).Where(value => value is not null).Select(value => value!)];
            bool before = Visible<TextBlock>(block => block.Text).Contains("Listening...");

            model.Active!.Chat.DictateCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            string[] recording = [.. Visible<TextBlock>(block => block.Text).Where(text => text is "Listening..." or "0:00"), .. Visible<TouchButton>(button => button.Content as string).Where(text => text is "Complete" or "Cancel")];

            model.Active.Chat.CompleteDictationCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            bool after = Visible<TextBlock>(block => block.Text).Contains("Listening...");
            string[] listed = [.. Visible<TextBlock>(block => block.Text).Where(text => text is "Turning speech into text..." or "Nothing was heard." or "ready text"), .. Visible<TouchButton>(button => button.Classes.Contains("deleteSaved") ? "delete" : null)];
            window.Close();
            return (before, recording, after, listed);
        });

        Assert.False(before);
        Assert.Equal(["Listening...", "0:00", "Complete", "Cancel"], recording);
        Assert.False(after);
        // Every entry can be deleted, one still being converted too.
        Assert.Equal(["Turning speech into text...", "Nothing was heard.", "ready text", "delete", "delete", "delete"], listed);
    }

    [Fact]
    public async Task HomeView_ShowsALoopIconNextToTheNameOfEachWorkspaceWhereALoopRuns()
    {
        WorkspaceInfo quiet = new() { Id = Guid.NewGuid(), Folder = "/work/quiet", LastUpdated = DateTimeOffset.UtcNow };
        WorkspaceInfo busy = new() { Id = Guid.NewGuid(), Folder = "/work/busy", LastUpdated = DateTimeOffset.UtcNow.AddDays(-1) };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [quiet, busy], Looping = [busy.Id] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });

        (string[] names, int icons) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 900, Height = 900, Content = view };
            window.Show();
            model.IsDrawerOpen = true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            string[] names = [.. model.Entries.Select(entry => entry.Text)];
            int icons = window.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Count(path => path.IsEffectivelyVisible && ToolTip.GetTip(path)?.ToString() == "A loop is running");
            window.Close();
            return (names, icons);
        });

        Assert.Equal(["busy", "quiet"], names);
        Assert.Equal(1, icons);
    }

    [Theory]
    [InlineData(360, 760, 9, 9)]
    [InlineData(1280, 760, 9, 1)]
    [InlineData(1280, 760, 1, 9)]
    [InlineData(1280, 560, 9, 9)]
    [InlineData(1280, 760, 2, 1)]
    public async Task Drawer_NeitherOfTheCompletedAndRunningSectionsPushesTheOtherOutOfSight(int width, int height, int completed, int running)
    {
        WorkspaceInfo[] done = [.. Enumerable.Range(1, completed).Select(number => new WorkspaceInfo { Id = Guid.NewGuid(), Folder = $"/work/done-{number}" })];
        WorkspaceInfo[] working = [.. Enumerable.Range(1, running).Select(number => new WorkspaceInfo { Id = Guid.NewGuid(), Folder = $"/work/working-{number}" })];
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [.. done, .. working], Busy = [.. working.Select(workspace => workspace.Id)], Finished = [.. done.Select(workspace => new FinishedWorkspace { WorkspaceId = workspace.Id, At = DateTimeOffset.UtcNow })] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });

        ((double Shown, double Needed, double Row, bool Inside)[] sections, double share, double listRoom, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Window.Height = height;
            screen.Model.IsDrawerOpen = true;
            screen.Settle();
            screen.Settle();
            DockPanel top = screen.Named<DockPanel>("TopSections");
            double Bottom(Control control) => Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(0, control.Bounds.Height), screen.Window)!.Value.Y;
            (double, double, double, bool)[] sections = [.. new[] { "Completed", "Running" }.Select(name =>
            {
                ScrollViewer scroller = screen.Named<ScrollViewer>($"{name}Scroller");
                double row = screen.Named<ItemsControl>($"{name}List").GetVisualDescendants().OfType<TouchButton>().First().Bounds.Height;
                return (scroller.Viewport.Height, scroller.Extent.Height, row, Bottom(scroller) <= Bottom(top) + 0.5);
            })];
            return (sections, top.Bounds.Height / screen.Named<Grid>("DrawerLists").Bounds.Height, screen.Named<ListBox>("DrawerList").Bounds.Height, screen.Misplaced(top));
        });

        Assert.All(sections, section => Assert.True(section.Inside, "A section reaches past the room of the two."));
        // Each shows at least most of a row, or all it has.
        Assert.All(sections, section => Assert.True(section.Shown >= Math.Min(section.Needed, section.Row * 0.7) - 0.5, $"A section shows {section.Shown} of {section.Needed} with rows of {section.Row}."));
        // One that is cut gets no less than the other, and one that is whole leaves what it does not need.
        Assert.All(new[] { (sections[0], sections[1]), (sections[1], sections[0]) }.Where(pair => pair.Item1.Shown < pair.Item1.Needed - 1), pair => Assert.True(pair.Item1.Shown >= pair.Item2.Shown - 1, $"The cut section shows {pair.Item1.Shown} and the other {pair.Item2.Shown}."));
        Assert.InRange(share, 0, 0.61);
        Assert.True(listRoom > 40, $"The list below has only {listRoom}.");
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1200)]
    public async Task HomeView_OpensTheSessionsFromTheTitleAndShowsASideSessionAsOne(int width)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/application", Service = AiService.Local };
        WorkspaceInfo side = new() { Id = Guid.NewGuid(), Folder = "/data/sessions/fix", Service = AiService.Local, Side = new SideSession { ParentId = workspace.Id, ParentName = "application", Name = "fix-login", Error = "Setting up the session failed: no" } };
        WorkspaceInfo integrating = new() { Id = Guid.NewGuid(), Folder = "/data/sessions/other", Service = AiService.Local, Side = new SideSession { ParentId = workspace.Id, ParentName = "application", Name = "other", State = SideSessionState.Integrating } };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace], Sessions = [side, integrating] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { Service = AiService.Local });
        connection.Setup(x => x.GetGitStatus(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main" });
        connection.Setup(x => x.GetGitChanges(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetUsage(AiService.Local, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.Local, Windows = [] });

        await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            model.Start(workspace.Id).GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = width, Height = 900, Content = view };
            window.Show();

            void Settle()
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(item => item.Name == name);
            bool Shows(string text) => window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.IsEffectivelyVisible && block.Text == text);
            List<Button> Buttons(Avalonia.Visual within) => [.. within.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible)];
            Button Labelled(Avalonia.Visual within, string text) => Buttons(within).Single(button => Equals(button.Content, text));

            Settle();
            Assert.False(Named<Border>("SideMarker").IsEffectivelyVisible);
            // The title is the button itself, with nothing beside its words to say that it opens something.
            Assert.Equal(["application"], Named<Button>("SessionsButton").GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text));
            // As much room is left of the words as right of them, so pointing at them shows a button around them.
            double before = Avalonia.VisualExtensions.TranslatePoint(Named<TextBlock>("TitleText"), new Avalonia.Point(), Named<Button>("SessionsButton"))!.Value.X;
            Assert.Equal(before, Named<Button>("SessionsButton").Bounds.Width - before - Named<TextBlock>("TitleText").Bounds.Width, 1.0);
            Named<Button>("SessionsButton").Command!.Execute(null);
            Settle();
            Grid list = Named<Grid>("SessionList");
            Assert.True(list.IsEffectivelyVisible);
            Assert.True(Shows("Main"));
            Assert.True(Shows("fix-login"));
            Assert.True(Shows("Bringing In"));
            // In each entry the name and the status start at the same place: at the entry's edge for main, and past the icon for a side session.
            double Left(Avalonia.Visual item) => Math.Round(Avalonia.VisualExtensions.TranslatePoint(item, new Avalonia.Point(), list)!.Value.X);
            T[] Parts<T>(string name) where T : Control => [.. list.GetVisualDescendants().OfType<T>().Where(item => item.Name == name)];
            TextBlock[] names = Parts<TextBlock>("SessionEntryName");
            TextBlock[] statuses = Parts<TextBlock>("SessionEntryStatus");
            Assert.Equal(model.Sessions.Entries.Count, names.Length);
            Assert.True(names.Length >= 3);
            Assert.Equal(names.Select(Left), statuses.Select(Left));
            double edge = Left(names[0].GetVisualAncestors().OfType<Button>().First()) + 8;
            Assert.Equal(edge, Left(names[0]));
            Assert.Equal([false, .. Enumerable.Repeat(true, names.Length - 1)], Parts<Avalonia.Controls.Shapes.Path>("SessionEntryIcon").Select(icon => icon.IsEffectivelyVisible));
            Assert.All(Parts<Avalonia.Controls.Shapes.Path>("SessionEntryIcon").Skip(1), icon => Assert.Equal(edge, Left(icon), 1.0));
            Assert.All(names.Skip(1), found => Assert.InRange(Left(found) - edge, 10, 24));
            // The heading of the list starts where its entries do.
            Assert.Equal(edge, Left(list.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == "Sessions")), 1.0);
            Assert.Single(Buttons(list), button => Equals(button.Content, "Cancel Bring In"));
            Button dots = Assert.Single(Buttons(list), button => Equals(button.Content, "⋯"));
            Assert.DoesNotContain(Buttons(list), button => Equals(button.Content, "Rename"));
            dots.Command!.Execute(dots.CommandParameter);
            Settle();

            foreach (string action in (string[])["Bring Into Main", "When Done: Bring Into Main", "Changes Since Session Start", "Rename", "Delete"])
            {
                Button button = Labelled(list, action);
                Avalonia.Point corner = Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(button.Bounds.Width, 0), window)!.Value;
                Assert.InRange(corner.X, button.Bounds.Width, width);
            }

            // Sessions are started from the message box, so the list only has the ones there are.
            Assert.DoesNotContain(Buttons(list), button => Equals(button.Content, "New Session"));

            model.Sessions.ChooseCommand.Execute(model.Sessions.Entries[1]);
            Settle();
            Assert.False(list.IsEffectivelyVisible);
            Assert.True(Named<Border>("SideMarker").IsEffectivelyVisible);
            TextBlock title = Named<TextBlock>("TitleText");
            Assert.Equal("application / fix-login", title.Text);
            Assert.True(title.Bounds.Width >= 100, $"the title has only {title.Bounds.Width} to show in");
            Button sessions = Named<Button>("SessionsButton");
            Assert.InRange(Avalonia.VisualExtensions.TranslatePoint(sessions, new Avalonia.Point(sessions.Bounds.Width, 0), window)!.Value.X, 0, width);
            Assert.True(Shows("Setting up the session failed: no"));

            model.Active!.ToggleSettingsCommand.Execute(null);
            Settle();
            Expand(window);
            string[] sections = [.. window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && block.Classes.Contains("group")).Select(block => block.Text ?? string.Empty)];
            Assert.DoesNotContain("Workspace", sections);
            Assert.DoesNotContain("Side sessions", sections);
            Assert.DoesNotContain("Isolation", sections);
            Assert.Contains("Instructions", sections);

            model.Active.Chat.Input = "do it";
            model.Active.OpenSendOptionsCommand.Execute(null);
            Settle();
            model.Active.SendOptions.IsFork = true;
            Settle();
            Grid panel = Named<Grid>("SendOptionsPanel");
            Assert.True(panel.IsEffectivelyVisible);
            Assert.Equal(["Current Commit:False", "Current Files:True"], panel.GetVisualDescendants().OfType<RadioButton>().Where(radio => radio.GroupName == "SessionStart").Select(radio => $"{radio.Content}:{radio.IsChecked}"));
            panel.GetVisualDescendants().OfType<RadioButton>().First(radio => radio.GroupName == "SessionStart").IsChecked = true;
            Settle();
            Assert.True(model.Active!.SendOptions.UseCurrentCommit);
            Assert.Equal("Start Session", Named<Button>("SendOptionsConfirm").Content);
            model.Active.SendOptions.CancelCommand.Execute(null);
            model.Sessions.CancelIntegrationCommand.Execute(model.Sessions.Entries[2]);
            Settle();
            Assert.Equal(("Cancel Bring In", "Keep Bringing In"), (Named<Button>("SessionConfirm").Content, Named<Button>("SessionDismiss").Content));
            window.Close();
            model.Dispose();
            return true;
        });
    }

    [Fact]
    public async Task HomeView_TakesKeysInTheSessionDialogsWithoutConfirmingWhatCannotBeUndone()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        WorkspaceInfo side = new() { Id = Guid.NewGuid(), Folder = "/data/sessions/fix", Side = new SideSession { ParentId = workspace.Id, ParentName = "app", Name = "fix-login" } };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace], Sessions = [side] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.RenameWorkspace(workspace.Id, "other", It.IsAny<CancellationToken>())).ReturnsAsync(workspace);

        await fixture.Dispatch(async () =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            await model.Start(workspace.Id);
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 900, Content = view };
            window.Show();

            async Task Settle()
            {
                await Task.Delay(50);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            async Task Press(Avalonia.Input.Key key, Avalonia.Input.PhysicalKey physical)
            {
                window.KeyPress(key, Avalonia.Input.RawInputModifiers.None, physical, null);
                await Settle();
            }

            await Settle();
            model.Sessions.ToggleCommand.Execute(null);
            await Settle();
            await Press(Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);
            Assert.False(model.Sessions.IsOpen);

            model.Sessions.ToggleCommand.Execute(null);
            model.Sessions.RenameCommand.Execute(model.Sessions.Entries[1]);
            await Settle();
            Assert.True(window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "SessionName").IsFocused);
            model.Sessions.Name = "better";
            await Press(Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter);
            connection.Verify(x => x.RenameSideSession(side.Id, "better", It.IsAny<CancellationToken>()), Times.Once);

            model.Sessions.IntegrateCommand.Execute(model.Sessions.Entries[1]);
            await Settle();
            await Press(Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter);
            Assert.Equal(SessionDialog.Integrate, model.Sessions.Dialog);
            connection.Verify(x => x.IntegrateSideSession(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            await Press(Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);
            Assert.Equal(SessionDialog.None, model.Sessions.Dialog);
            model.Sessions.IsOpen = false;

            model.BeginRenameCommand.Execute(null);
            await Settle();
            TextBox name = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.IsEffectivelyVisible && box.Text == "app");
            name.Focus();
            model.RenameText = "other";
            await Press(Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter);
            connection.Verify(x => x.RenameWorkspace(workspace.Id, "other", It.IsAny<CancellationToken>()), Times.Once);
            window.Close();
            model.Dispose();
            return true;
        });
    }

    [Fact]
    public async Task HomeView_DrawsTheBranchOfASideSessionDashedWithItsName()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetGitStatus(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main" });
        connection.Setup(x => x.GetGitChanges(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetGitHistory(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GitHistory
        {
            Commits = [new GitCommit { Hash = "abcdef123456", Parents = [], Author = "a", Date = DateTimeOffset.UtcNow, Subject = "first", Refs = [new GitRef { Name = "main", Kind = GitRefKind.Branch, IsCurrent = true }, new GitRef { Name = "fix-login", Kind = GitRefKind.Session }] }],
            HasMore = false
        });

        (int dashed, bool named) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, ClientLayout.Panels);
            model.Start(workspace.Id).GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1200, Height = 900, Content = view };
            window.Show();
            model.Active!.ShowHistoryCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            int dashed = window.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Rectangle>().Count(outline => outline.Name == "SessionRefOutline" && outline.IsEffectivelyVisible && outline.StrokeDashArray is { Count: > 0 } && outline.Bounds.Width > 20);
            bool named = window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.IsEffectivelyVisible && block.Text == "fix-login");
            window.Close();
            model.Dispose();
            return (dashed, named);
        });

        Assert.Equal((1, true), (dashed, named));
    }

    private WorkspaceInfo Repository()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = true, Branch = "main" });
        return workspace;
    }

    private SavedInput Queued(string text) => new() { Id = Guid.NewGuid(), Text = text, Time = DateTimeOffset.UtcNow, IsQueued = true };

    private SavedInput Kept(string text) => new() { Id = Guid.NewGuid(), Text = text, Time = DateTimeOffset.UtcNow, AutoCommit = false };

    private void Tell(Guid id, Agenda agenda) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.AgendaChanged, WorkspaceId = id, Agenda = agenda });

    [Theory]
    [InlineData(360, "", false)]
    [InlineData(360, "", true)]
    [InlineData(360, "some words", false)]
    [InlineData(360, "some words", true)]
    [InlineData(1280, "", true)]
    [InlineData(1280, "some words", true)]
    public async Task MessageBox_KeepsEveryButtonOnScreenWithoutOverlapWhateverItOffers(int width, string typed, bool working)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([Queued("run next"), Kept("kept")]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [], Working = working, AutoCommit = working ? AutoCommitState.On : AutoCommitState.Off });
        connection.Setup(x => x.GetLoop(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new LoopInfo { Settings = new LoopSettings { Prompt = "x" }, StartedAt = DateTimeOffset.UnixEpoch });

        (string[] shown, string[] problems, double box, string above, bool across) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels, Mock.Of<IVoiceRecorder>());
            screen.Model.Active!.Chat.Input = typed;
            screen.Settle();
            AdaptiveRow row = screen.Named<AdaptiveRow>("ChatInputRow");
            string[] shown = [.. screen.Named<WrapPanel>("ChatButtons").Children.OfType<TouchButton>().Where(button => button.IsEffectivelyVisible).Select(button => button.Name ?? $"{ToolTip.GetTip(button)}".Split(':')[0].Split(' ')[0])];
            string[] problems = screen.Misplaced(row);
            double box = screen.Named<TextBox>("ChatInput").Bounds.Width;
            TouchButton commit = screen.Named<TouchButton>("AutoCommitButton");
            bool note = screen.Window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.IsEffectivelyVisible && block.Text == "The running work still commits.");
            string above = $"{(commit.IsEffectivelyVisible ? screen.Named<TextBlock>("AutoCommitLabel").Text : "no commit button")}|{(note ? "a note" : "no note")}";
            problems = [.. problems, .. screen.Misplaced((Control)commit.Parent!)];
            // The button is a bar from one side of the message box and its buttons to the other.
            double Left(Control control) => Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(), screen.Window)!.Value.X;
            bool across = !commit.IsEffectivelyVisible || Math.Abs(Left(commit) - Left(row)) < 1 && Math.Abs(commit.Bounds.Width - row.Bounds.Width) < 1;
            return (shown, problems, box, above, across);
        });

        string[] expected = typed.Length > 0 ? ["CancelLoopButton", "AddButton", "PlanButton", "SendButton"] : working ? ["StoredInputsButton", "CancelLoopButton", "AddButton", "PlanButton", "SavedPromptsButton", "Pause", "Stop"] : ["StoredInputsButton", "CancelLoopButton", "AddButton", "PlanButton", "SavedPromptsButton"];
        Assert.Equal(expected, shown);
        Assert.Empty(problems);
        Assert.True(box >= 70, $"The message box is {box} wide.");
        Assert.Equal(!working ? "no commit button|no note" : "When Done: Commit|no note", above);
        Assert.True(across, "The When Done button does not reach across the message box.");
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task StatusLine_ShowsTheStatusAndEveryButtonThatAppliesWithoutClippingAndOpensTheStoredInputs(int width)
    {
        WorkspaceInfo workspace = Repository();
        SavedInput queued = Queued("a rather long queued input that says in many words what the AI is to do after the work it does now");
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([queued]);
        connection.Setup(x => x.GetQueuedWork(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new QueueStatus { Position = 2 });
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [], LimitPause = new LimitPause { Window = "5h", PercentUsed = 96, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow } });

        (bool hidden, string[] buttons, string[] problems, string text, bool opened, string[] rows, int commitToggles, string[] panelProblems, bool asked) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Model.Active!.Chat.LimitPause?.ToString();
            Tell(workspace.Id, new Agenda
            {
                IsStopped = true,
                Status = "Stopped · 3 up next, and a status that is long enough to need more than one line on a narrow screen",
                Items =
                [
                    new AgendaItem { Kind = AgendaKind.Retry, Title = "Try the interrupted work again", Waiting = "usage limit reached", At = DateTimeOffset.UtcNow },
                    new AgendaItem { Kind = AgendaKind.BringIn, Id = Guid.NewGuid(), Title = "Bring in a-session-with-a-rather-long-name-of-its-own", AutoCommit = true },
                    new AgendaItem { Kind = AgendaKind.Queued, Id = queued.Id, Title = queued.Text, AutoCommit = false }
                ]
            });
            screen.Settle();
            Border line = screen.Named<Border>("StatusLine");
            string[] buttons = [.. screen.Named<WrapPanel>("StatusButtons").Children.OfType<Button>().Where(button => button.IsEffectivelyVisible).Select(button => $"{button.Content}")];
            string[] problems = screen.Misplaced(line);
            string text = screen.Named<TextBlock>("StatusText").Text!;
            Button status = screen.Named<Button>("StatusButton");
            status.Command!.Execute(null);
            screen.Settle();
            StoredInputsView panel = screen.Named<StoredInputsView>("StoredInputsPanel");
            bool opened = panel.IsEffectivelyVisible;
            string[] rows = [.. panel.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button.Content is string).Select(button => (string)button.Content!)];
            int toggles = panel.GetVisualDescendants().OfType<Button>().Count(button => button.IsEffectivelyVisible && button.Classes.Contains("agendaCommit"));
            string[] panelProblems = screen.Misplaced(panel);
            Button delete = panel.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && button.Classes.Contains("deleteSaved"));
            delete.Command!.Execute(delete.CommandParameter);
            screen.Settle();
            bool asked = screen.Named<Border>("DeleteSavedInputDialog").IsEffectivelyVisible;
            screen.Model.Active.Chat.CancelDeleteSavedInputCommand.Execute(null);
            screen.Model.Active.Chat.IsStoredInputsOpen = false;
            Tell(workspace.Id, new Agenda());
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LimitPauseChanged, WorkspaceId = workspace.Id });
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.QueueChanged, WorkspaceId = workspace.Id });
            screen.Settle();
            bool hidden = !line.IsEffectivelyVisible;
            return (hidden, buttons, problems, text, opened, rows, toggles, panelProblems, asked);
        });

        Assert.Equal(["Resume", "Skip Failed Work", "Cancel Auto Resume"], buttons);
        Assert.Empty(problems);
        Assert.StartsWith("Stopped · 3 up next", text);
        Assert.True(opened);
        // Work that is stopped says so in the list too, with the way to resume it.
        Assert.Equal(["Close", "Resume"], rows);
        // The bring-in has one, and the queued input has the one every stored input has.
        Assert.Equal(1, commitToggles);
        Assert.Empty(panelProblems);
        Assert.True(asked);
        Assert.True(hidden);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task LoopIndicator_OpensAnEditorOfTheLoopWhoseChangesAreSavedFromIt(int width)
    {
        WorkspaceInfo workspace = Repository();
        LoopSettings running = new() { Prompt = "check the build and fix what fails, as often as it takes", IntervalSeconds = 600, Condition = LoopCondition.UntilWindow, Window = "Week", Percent = 80, AutoCommit = true };
        LoopInfo loop = new() { Settings = running, StartedAt = DateTimeOffset.UtcNow, Runs = 2, NextRunAt = DateTimeOffset.UtcNow.AddMinutes(9) };
        connection.Setup(x => x.GetLoop(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(loop);
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [new UsagePeriod { Name = "Session", PercentUsed = 1, WindowMinutes = 300 }, new UsagePeriod { Name = "Week", PercentUsed = 1, WindowMinutes = 10080 }] });
        LoopSettings? saved = null;
        connection.Setup(x => x.UpdateLoop(workspace.Id, It.IsAny<LoopSettings>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Callback((Guid _, LoopSettings settings, DateTimeOffset _, CancellationToken _) => saved = settings).Returns(Task.CompletedTask);

        (bool[] closed, string[] shown, string[] problems, bool[] ended) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            Grid panel = screen.Named<Grid>("LoopEditorPanel");
            bool before = panel.IsEffectivelyVisible;
            Click(screen.Window, screen.Named<TouchButton>("LoopIndicatorButton"));
            screen.Settle();
            T[] Seen<T>() where T : Control => [.. panel.GetVisualDescendants().OfType<T>().Where(item => item.IsEffectivelyVisible)];
            ComboBox[] boxes = Seen<ComboBox>();
            string[] shown =
            [
                $"{panel.IsEffectivelyVisible}",
                MadeOf(screen, "LoopEditorPanel"),
                screen.Named<TextBlock>("LoopEditorStatus").Text!,
                // What was chosen stays chosen once the usage windows were read.
                $"{(boxes[0].SelectedItem as LoopConditionChoice)?.Condition} {boxes[1].SelectedItem} of {boxes[1].ItemCount}",
                string.Join(' ', Seen<NumericUpDown>().Select(box => $"{box.Value:0.##}")),
                string.Join(' ', Seen<RadioButton>().Select(radio => $"{radio.Content}{(radio.IsChecked == true ? "*" : string.Empty)}")),
                $"{screen.Named<Button>("LoopEditorClose").Content} {screen.Named<Button>("LoopEditorSave").Content}"
            ];
            string[] problems = screen.Misplaced(screen.Named<Border>("LoopEditorCard"));
            Click(screen.Window, Within<TouchButton>(screen, "LoopEditorPanel", "EditPromptButton"));
            screen.Settle();
            Within<TextBox>(screen, "PromptEditorPanel", "ListedCustomPrompt").Text = "check the tests";
            screen.Settle();
            Click(screen.Window, Within<TouchButton>(screen, "PromptEditorPanel", "PromptListingConfirm"));
            screen.Settle();
            Seen<RadioButton>()[2].IsChecked = true;
            screen.Settle();
            Click(screen.Window, screen.Named<Button>("LoopEditorSave"));
            screen.Settle();
            bool afterSave = panel.IsEffectivelyVisible;
            Click(screen.Window, screen.Named<TouchButton>("LoopIndicatorButton"));
            screen.Settle();
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LoopChanged, WorkspaceId = workspace.Id, Text = "The loop made all its runs." });
            screen.Settle();
            bool[] ended = [panel.IsEffectivelyVisible, screen.Named<Button>("LoopEditorSave").IsEffectivelyEnabled, screen.Named<TextBlock>("LoopEditorStatus").Text!.StartsWith("This loop has ended", StringComparison.Ordinal)];
            Click(screen.Window, screen.Named<Button>("LoopEditorClose"));
            screen.Settle();
            return (new[] { before, afterSave, panel.IsEffectivelyVisible }, shown, problems, ended);
        });

        Assert.Equal([false, false, false], closed);
        Assert.Equal("True", shown[0]);
        Assert.Equal("Custom", shown[1]);
        Assert.StartsWith("2 runs so far. The next prompt is sent in", shown[2]);
        Assert.Equal("UntilWindow Week of 2", shown[3]);
        Assert.Equal("10 80", shown[4]);
        Assert.Equal("Commit Commit Each Round* Don't Commit", shown[5]);
        Assert.Equal("Close Save", shown[6]);
        Assert.Empty(problems);
        Assert.Equal(running with { Prompt = "check the tests", AutoCommit = false }, saved);
        // The editor of a loop that ends under it stays, with what was typed, but saves nothing.
        Assert.Equal([true, false, true], ended);
    }

    [Theory]
    [InlineData("escape", true, "closed")]
    [InlineData("enter", true, "saved")]
    [InlineData("enter on close", true, "closed")]
    [InlineData("beside", true, "open")]
    public async Task LoopEditor_EnterSavesAndEscapeClosesAsInSendOptions(string how, bool computer, string happens)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetLoop(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new LoopInfo { Settings = new LoopSettings { Prompt = "x" }, StartedAt = DateTimeOffset.UtcNow });

        string result = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 900, computer ? ClientLayout.Panels : ClientLayout.Tabs);
            screen.Model.Active!.EditLoopCommand.Execute(null);
            screen.Settle();

            if (how == "enter on close")
            {
                screen.Named<Button>("LoopEditorClose").Focus();
            }

            screen.Settle();

            if (how == "beside")
            {
                screen.Window.MouseDown(new Avalonia.Point(3, 3), Avalonia.Input.MouseButton.Left);
                screen.Window.MouseUp(new Avalonia.Point(3, 3), Avalonia.Input.MouseButton.Left);
            }
            else
            {
                Avalonia.Input.Key key = how == "escape" ? Avalonia.Input.Key.Escape : Avalonia.Input.Key.Enter;
                screen.Window.KeyPress(key, how.StartsWith("shift", StringComparison.Ordinal) ? Avalonia.Input.RawInputModifiers.Shift : Avalonia.Input.RawInputModifiers.None, key == Avalonia.Input.Key.Escape ? Avalonia.Input.PhysicalKey.Escape : Avalonia.Input.PhysicalKey.Enter, null);
            }

            screen.Settle();
            bool wasSaved = connection.Invocations.Any(call => call.Method.Name == nameof(IServerConnection.UpdateLoop));
            return wasSaved ? "saved" : !screen.Model.Active.LoopEditor.IsOpen ? "closed" : "open";
        });

        Assert.Equal(happens, result);
    }

    [Theory]
    [InlineData("escape", true, "left")]
    [InlineData("enter", true, "done")]
    [InlineData("shift in prompt", true, "line")]
    [InlineData("enter in prompt", true, "done")]
    [InlineData("enter in prompt", false, "line")]
    [InlineData("beside", true, "left")]
    public async Task PromptEditor_TakesTheKeysOverTheLoopEditorWhichGetsThemBack(string how, bool computer, string happens)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetLoop(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new LoopInfo { Settings = new LoopSettings { Prompt = "x" }, StartedAt = DateTimeOffset.UtcNow });
        connection.Setup(x => x.GetSavedPrompts(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(offered);

        (bool opened, string result, bool stayed, bool closed, bool unsaved) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 900, computer ? ClientLayout.Panels : ClientLayout.Tabs);
            Window window = screen.Window;
            screen.Model.Active!.EditLoopCommand.Execute(null);
            screen.Settle();
            Click(window, Within<TouchButton>(screen, "LoopEditorPanel", "EditPromptButton"));
            Grid listing = screen.Named<Grid>("PromptEditorPanel");
            Wait(() => listing.GetVisualDescendants().OfType<CheckBox>().Count(box => box.IsEffectivelyVisible) == offered.Length + 1, 5000);
            screen.Settle();
            TextBox box = Within<TextBox>(screen, "PromptEditorPanel", "ListedCustomPrompt");
            // It opens on what the loop sends.
            bool opened = listing.IsVisible && box.IsEffectivelyVisible && box.Text == "x" && Within<TextBlock>(screen, "PromptEditorPanel", "PromptListingTitle").Text == "Edit Prompt" && Equals(Within<TouchButton>(screen, "PromptEditorPanel", "PromptListingConfirm").Content, "Done");

            if (how.EndsWith("in prompt", StringComparison.Ordinal))
            {
                box.Focus();
                box.CaretIndex = 1;
                screen.Settle();
            }

            void Press(Avalonia.Input.Key key, Avalonia.Input.RawInputModifiers modifiers = Avalonia.Input.RawInputModifiers.None)
            {
                window.KeyPress(key, modifiers, key == Avalonia.Input.Key.Escape ? Avalonia.Input.PhysicalKey.Escape : Avalonia.Input.PhysicalKey.Enter, null);
                screen.Settle();
            }

            if (how == "beside")
            {
                window.MouseDown(new Avalonia.Point(3, 3), Avalonia.Input.MouseButton.Left);
                window.MouseUp(new Avalonia.Point(3, 3), Avalonia.Input.MouseButton.Left);
                screen.Settle();
            }
            else
            {
                Press(how == "escape" ? Avalonia.Input.Key.Escape : Avalonia.Input.Key.Enter, how.StartsWith("shift", StringComparison.Ordinal) ? Avalonia.Input.RawInputModifiers.Shift : Avalonia.Input.RawInputModifiers.None);
            }

            string result = listing.IsVisible ? box.Text!.Contains('\n') ? "line" : "open" : screen.Model.Active.PromptEditor.IsOpen ? "hidden" : how is "escape" or "beside" ? "left" : "done";
            bool stayed = screen.Model.Active.LoopEditor.IsOpen;

            if (listing.IsVisible)
            {
                return (opened, result, stayed, true, true);
            }

            // The keys are about the loop editor again.
            Press(Avalonia.Input.Key.Escape);
            return (opened, result, stayed, !screen.Model.Active.LoopEditor.IsOpen, connection.Invocations.All(call => call.Method.Name != nameof(IServerConnection.UpdateLoop)));
        });

        Assert.True(opened);
        Assert.Equal(happens, result);
        Assert.True(stayed);
        Assert.True(closed, "Escape did not reach the loop editor again.");
        Assert.True(unsaved);
    }

    [Fact]
    public async Task PauseIndicator_PopsUpWordsInTheirOwnColorsAlsoWhileTheBarIsColoredForWork()
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.ContinueLimitPause(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("no"));

        string[] colors = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, 1280);
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = true });
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LimitPauseChanged, WorkspaceId = workspace.Id, LimitPause = new LimitPause { Window = "5h", PercentUsed = 96, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow } });
            screen.Settle();
            TouchButton indicator = screen.Named<TouchButton>("LimitPauseIndicatorButton");
            Flyout flyout = (Flyout)indicator.Flyout!;
            StackPanel panel = (StackPanel)flyout.Content!;
            Click(screen.Window, indicator);
            Wait(() => flyout.IsOpen && panel.IsEffectivelyVisible, 5000);
            screen.Settle();
            Click(screen.Window, panel.Children.OfType<Button>().Single());
            screen.Settle();
            Assert.Contains("working", indicator.GetVisualAncestors().OfType<Border>().First(border => border.Classes.Contains("topbar")).Classes);
            Avalonia.Media.Color Of(string resource) => ((Avalonia.Media.ISolidColorBrush)Avalonia.Application.Current!.FindResource(resource)!).Color;
            return panel.Children.OfType<TextBlock>().Select(block => new[] { "Text", "Muted", "Danger", "OnWorking" }.First(name => Of(name) == ((Avalonia.Media.ISolidColorBrush)block.Foreground!).Color)).ToArray();
        });

        Assert.Equal(["Text", "Muted", "Danger"], colors);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task PauseIndicator_OffersToContinueAnywayWhileSomeOfTheWindowIsLeftAndClosesOnceThePauseEnds(int width)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.ContinueLimitPause(workspace.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteException("The 5h usage window is used up, so the AI cannot go on until it resets."));
        LimitPause Paused(double percent) => new() { Window = "5h", PercentUsed = percent, MaxPercent = 95, PausedAt = DateTimeOffset.UtcNow, NextCheckAt = DateTimeOffset.UtcNow.AddMinutes(15) };
        void Tell(LimitPause? pause) => connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.LimitPauseChanged, WorkspaceId = workspace.Id, LimitPause = pause });

        (string[] offered, string[] problems, string[] refused, string[] usedUp, bool[] open, bool whole) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            Tell(Paused(96));
            screen.Settle();
            TouchButton indicator = screen.Named<TouchButton>("LimitPauseIndicatorButton");
            Flyout flyout = (Flyout)indicator.Flyout!;
            StackPanel panel = (StackPanel)flyout.Content!;
            Click(screen.Window, indicator);
            Wait(() => flyout.IsOpen && panel.IsEffectivelyVisible, 5000);
            screen.Settle();
            string[] Shown() => [.. panel.Children.Where(child => child.IsEffectivelyVisible).Select(child => child is TextBlock block ? block.Text! : $"[{((Button)child).Content}]")];
            List<bool> open = [flyout.IsOpen];
            string[] offered = Shown();
            string[] problems = screen.Misplaced(panel);
            // A button as wide as what pops up, not one squeezed to the size of those of the top bar it hangs from.
            Button button = panel.Children.OfType<Button>().Single();
            bool whole = Math.Abs(button.Bounds.Width - panel.Bounds.Width) < 1 && button.Bounds.Height >= 30 && button.Padding.Left > 0;
            Click(screen.Window, panel.Children.OfType<Button>().Single());
            screen.Settle();
            string[] refused = Shown();
            problems = [.. problems, .. screen.Misplaced(panel)];
            open.Add(flyout.IsOpen);
            Tell(Paused(100));
            screen.Settle();
            string[] usedUp = Shown();
            Tell(null);
            screen.Settle();
            open.Add(flyout.IsOpen);
            return (offered, problems, refused, usedUp, open.ToArray(), whole);
        });

        Assert.Equal(2, offered.Length);
        Assert.Contains("5h usage window is at 96%", offered[0]);
        Assert.Equal("[Continue Anyway]", offered[1]);
        Assert.True(whole, "The button is not as wide as what pops up.");
        Assert.Empty(problems);
        Assert.Equal("The 5h usage window is used up, so the AI cannot go on until it resets.", refused[1]);
        Assert.Equal("[Continue Anyway]", refused[2]);
        Assert.Contains("is at 100%", usedUp[0]);
        Assert.Equal("None of that usage window is left, so the AI cannot go on until it resets.", usedUp[1]);
        Assert.DoesNotContain("[Continue Anyway]", usedUp);
        Assert.Equal([true, true, false], open);
        connection.Verify(x => x.ContinueLimitPause(workspace.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task SendOptions_ShowsTheChoicesOfEachModeWithoutClippingAndNamesWhatItsButtonDoes(int width)
    {
        WorkspaceInfo workspace = Repository();
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());

        (string[] confirms, string[] choices, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Model.Active!.Chat.Input = "do it";
            screen.Model.Active.OpenSendOptionsCommand.Execute(null);
            screen.Settle();
            SendOptionsViewModel options = screen.Model.Active.SendOptions;
            Grid panel = screen.Named<Grid>("SendOptionsPanel");
            Border card = screen.Named<Border>("SendOptionsCard");
            List<string> confirms = [];
            List<string> choices = [];
            List<string> problems = [];

            foreach (Action choose in new Action[] { () => options.IsSend = true, () => options.IsQueue = true, () => { options.IsSend = true; options.IsRepeat = true; }, () => options.IsFork = true, () => options.IsDraft = true })
            {
                choose();
                screen.Settle();
                confirms.Add($"{screen.Named<Button>("SendOptionsConfirm").Content}");
                choices.Add(string.Join(',', panel.GetVisualDescendants().OfType<RadioButton>().Where(radio => radio.IsEffectivelyVisible && radio.GroupName is "SendDone" or "SessionDone" or "SessionStart").Select(radio => $"{radio.Content}{(radio.IsChecked == true ? "*" : string.Empty)}")));
                problems.AddRange(screen.Misplaced(card));
            }

            return (confirms.ToArray(), choices.ToArray(), problems.ToArray());
        });

        Assert.Equal(["Send", "Queue", "Start Loop", "Start Session", "Save Draft"], confirms);
        Assert.Equal(["Commit,Don't Commit*", "Commit*,Don't Commit", "Commit,Commit Each Round,Don't Commit*", "Current Commit,Current Files*,Bring Into Main*,Keep Separate", "Commit,Commit Each Round,Don't Commit*"], choices);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(360, false)]
    [InlineData(360, true)]
    [InlineData(1280, false)]
    [InlineData(1280, true)]
    public async Task StoredInputs_ClickingACardOpensSendOptionsOnItWithEverythingOnScreen(int width, bool queued)
    {
        WorkspaceInfo workspace = Repository();
        SavedInput input = (queued ? Queued("fix it\nAttached file: /data/0123abcd-a-file-with-a-very-long-name-that-cannot-fit-in-one-line-of-a-phone.txt") : Kept("fix it")) with { Repeat = queued ? null : new LoopSettings { Prompt = "fix it", Condition = LoopCondition.UntilTime, Until = DateTimeOffset.Now.AddDays(1) } };
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([input]);
        connection.Setup(x => x.GetUsage(It.IsAny<AiService>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });

        (bool[] shown, string text, string confirm, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Model.Active!.Chat.ToggleStoredInputsCommand.Execute(null);
            screen.Settle();
            Click(screen.Window, screen.Named<TextBlock>("StoredInputText"));
            SendOptionsViewModel options = screen.Model.Active.SendOptions;
            Wait(() => options.ConfirmCommand.CanExecute(null), 5000);
            screen.Settle();
            bool[] shown = [
                screen.Named<Grid>("SendOptionsPanel").IsEffectivelyVisible,
                Within<TextBox>(screen, "SendOptionsPanel", "SendOptionsPromptText").IsEffectivelyVisible,
                Within<AttachmentsView>(screen, "SendOptionsPanel", "SendOptionsFiles").IsEffectivelyVisible,
                screen.Named<Grid>("SendOptionsPanel").GetVisualDescendants().OfType<DatePicker>().Any(picker => picker.IsEffectivelyVisible)
            ];
            return (shown, Within<TextBox>(screen, "SendOptionsPanel", "SendOptionsPromptText").Text!, $"{screen.Named<Button>("SendOptionsConfirm").Content}", screen.Misplaced(screen.Named<Border>("SendOptionsCard")));
        });

        Assert.Equal([true, true, true, !queued], shown);
        Assert.Equal(("fix it", queued ? "Queue" : "Save Draft"), (text, confirm));
        Assert.Empty(problems);
        connection.Verify(x => x.DiscardSavedInput(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task StoredInputs_ListWhatIsQueuedAboveTheDraftsWithEveryInputInACardOfTheSameForm(int width)
    {
        WorkspaceInfo workspace = Repository();
        SavedInput queued = Queued("queued one that goes on for long enough to need a second line also on the widest of the screens it is tried on, and a third on a phone");
        SavedInput attached = Queued("look at this\nAttached file: /data/0123abcd-a-file-with-a-very-long-name-that-cannot-fit-in-one-line-of-a-phone.txt");
        SavedInput kept = Kept("kept") with { Repeat = new LoopSettings { Prompt = "kept", Condition = LoopCondition.Runs, Runs = 3 } };
        SavedInput also = new() { Id = Guid.NewGuid(), Text = "also kept", Time = DateTimeOffset.UtcNow };
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([queued, attached, kept, also]);

        (string[] headings, string[] queue, string[] drafts, string[] actions, double[] sizes, string[] texts, bool below, string[] problems, string taken) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            Tell(workspace.Id, new Agenda
            {
                Items =
                [
                    new AgendaItem { Kind = AgendaKind.Loop, Title = "Loop: check the work" },
                    new AgendaItem { Kind = AgendaKind.Queued, Id = queued.Id, Title = "queued one", Waiting = "it could not be sent" }
                ]
            });
            screen.Model.Active!.Chat.ToggleStoredInputsCommand.Execute(null);
            screen.Settle();
            StoredInputsView panel = screen.Named<StoredInputsView>("StoredInputsPanel");
            Control queuedList = screen.Named<ItemsControl>("QueuedList");
            Control draftList = screen.Named<ItemsControl>("DraftList");
            Border[] Cards(Control list) => [.. list.GetVisualDescendants().OfType<Border>().Where(border => border.Classes.Contains("storedCard"))];
            string[] Texts(Control root) => [.. root.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty)];
            string Kind(Border card) => $"{card.Name} {Texts(card)[0].Split(' ')[0]}";
            double Top(Control control) => Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(), panel)!.Value.Y;
            string[] headings = [.. new[] { "QueuedHeading", "DraftsHeading" }.Select(name => string.Join(' ', Texts(screen.Named<StackPanel>(name))))];
            string[] queue = [.. Cards(queuedList).Select(Kind)];
            string[] drafts = [.. Cards(draftList).Select(Kind)];
            Border[] inputs = [.. Cards(queuedList).Concat(Cards(draftList)).Where(card => card.Name == "StoredInput")];
            // The buttons of an input are the same wherever it is listed.
            string[] actions = [.. inputs.Select(card => string.Join(',', card.GetVisualDescendants().OfType<TouchButton>().Where(button => button.IsEffectivelyVisible && button.Classes.Contains("cardAction")).Select(button => button.Classes.Last(name => name.EndsWith("Saved", StringComparison.Ordinal) || name.StartsWith("saved", StringComparison.Ordinal) || name.StartsWith("move", StringComparison.Ordinal) || name == "editQueued"))))];
            double[] sizes = [.. inputs.SelectMany(card => card.GetVisualDescendants().OfType<TouchButton>().Where(button => button.IsEffectivelyVisible && button.Classes.Contains("cardAction"))).SelectMany(button => new[] { button.Bounds.Width, button.Bounds.Height }).Distinct()];
            string[] texts = Texts(panel);
            bool below = Top(queuedList) < Top(screen.Named<StackPanel>("DraftsHeading")) && Top(screen.Named<StackPanel>("DraftsHeading")) < Top(draftList);
            string[] problems = screen.Misplaced(panel);
            TouchButton load = Cards(draftList)[0].GetVisualDescendants().OfType<TouchButton>().Single(button => button.Name == "OpenStoredInputButton");
            // The whole width of a card opens the input, not the words alone.
            string taken = $"{load.Command == screen.Model.Active.OpenStoredCommand} {((SavedInput)load.CommandParameter!).Text} {load.Bounds.Width >= Cards(draftList)[0].Bounds.Width - 3}";
            return (headings, queue, drafts, actions, sizes, texts, below, problems, taken);
        });

        Assert.Equal(["Queued 2", "Drafts 2"], headings);
        Assert.Equal(["AutomaticItem Loop:", "StoredInput queued", "StoredInput look"], queue);
        Assert.Equal(["StoredInput kept", "StoredInput also"], drafts);
        // A queued input can be moved, and everything else is chosen in Send Options.
        Assert.Equal(["moveUp,moveDown,deleteSaved", "moveUp,moveDown,deleteSaved", "deleteSaved", "deleteSaved"], actions);
        Assert.Contains("Repeats · 3 runs", texts);
        Assert.Equal([32], sizes);
        Assert.Contains("it could not be sent", texts);
        Assert.Contains("a-file-with-a-very-long-name-that-cannot-fit-in-one-line-of-a-phone.txt", texts);
        Assert.DoesNotContain(texts, text => text.Contains("Attached file:", StringComparison.Ordinal));
        Assert.True(below);
        Assert.Empty(problems);
        Assert.Equal("True kept True", taken);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task StoredInputs_MoveQueuedInputsAndLeaveTheTimeItsWidth(int width)
    {
        Repository();
        SavedInput first = Queued(string.Join(' ', Enumerable.Repeat("a long queued input", 40)));
        SavedInput second = Queued("second\nAttached file: /data/0123abcd-a-file-with-a-very-long-name-that-cannot-fit-in-one-line-of-a-phone.txt");
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([first, second]);

        (string enabled, string[] problems, bool oneLine) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Model.Active!.Chat.ToggleStoredInputsCommand.Execute(null);
            screen.Settle();
            StoredInputsView panel = screen.Named<StoredInputsView>("StoredInputsPanel");
            TouchButton[] Buttons(string name) => [.. panel.GetVisualDescendants().OfType<TouchButton>().Where(button => button.Classes.Contains(name))];
            string enabled = string.Join(' ', new[] { "moveUp", "moveDown" }.Select(name => string.Join(',', Buttons(name).Select(button => button.IsEffectivelyEnabled))));
            TouchButton up = Buttons("moveUp")[1];
            up.Command!.Execute(up.CommandParameter);
            screen.Settle();
            // The buttons leave the time its width, however many there are.
            bool oneLine = panel.GetVisualDescendants().OfType<TextBlock>().Where(block => block.Name == "StoredInputTime").All(block => block.Bounds.Height < 20);
            return (enabled, screen.Misplaced(panel), oneLine);
        });

        Assert.Equal("False,True True,False", enabled);
        Assert.Empty(problems);
        Assert.True(oneLine);
        connection.Verify(x => x.MoveQueuedInput(It.IsAny<Guid>(), second.Id, -1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task StoredInputs_LeaveOutASectionThatIsEmpty(int width)
    {
        Repository();
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        (string[] texts, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Model.Active!.Chat.ToggleStoredInputsCommand.Execute(null);
            screen.Settle();
            StoredInputsView panel = screen.Named<StoredInputsView>("StoredInputsPanel");
            string[] texts = [.. panel.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty)];
            return (texts, screen.Misplaced(panel));
        });

        Assert.Equal(["Stored Inputs", "Close"], texts);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task StoredInputs_OpenAtTheirTopAndAtTheDraftsForANewRecording(int width)
    {
        Repository();
        SavedInput[] queued = [.. Enumerable.Range(1, 14).Select(number => Queued($"queued {number}"))];
        SavedInput converting = new() { Id = Guid.NewGuid(), Text = string.Empty, Time = DateTimeOffset.UtcNow, IsConverting = true };
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(queued);
        connection.Setup(x => x.TranscribeSavedInput(It.IsAny<Guid>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>())).ReturnsAsync([.. queued, converting, .. Enumerable.Range(1, 8).Select(number => Kept($"kept {number}"))]);
        Mock<IVoiceRecorder> recorder = new();
        recorder.SetupGet(x => x.SampleRate).Returns(16000);
        recorder.Setup(x => x.Start(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        recorder.Setup(x => x.Stop()).ReturnsAsync(new byte[16000 * 2]);

        (double heading, bool seen, double reopened) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels, recorder.Object);
            ChatViewModel chat = screen.Model.Active!.Chat;
            chat.DictateCommand.Execute(null);
            screen.Settle();
            chat.CompleteDictationCommand.Execute(null);
            screen.Settle();
            ScrollViewer scroller = screen.Named<ScrollViewer>("StoredInputsScroller");
            double Place(Control control) => Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(), scroller)!.Value.Y;
            double heading = Place(screen.Named<StackPanel>("DraftsHeading"));
            TextBlock pending = scroller.GetVisualDescendants().OfType<TextBlock>().Single(block => block.IsEffectivelyVisible && block.Text == "Turning speech into text...");
            bool seen = Place(pending) > 0 && Place(pending) < scroller.Bounds.Height;
            chat.CloseStoredInputsCommand.Execute(null);
            screen.Settle();
            chat.ToggleStoredInputsCommand.Execute(null);
            screen.Settle();
            return (heading, seen, scroller.Offset.Y);
        });

        // The drafts come to the top, with the room above their heading.
        Assert.InRange(heading, 15, 17);
        Assert.True(seen);
        Assert.Equal(0, reopened);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task Activity_HasItsOwnTabWithEntriesThatExpandAndALoadMoreButton(int width)
    {
        WorkspaceInfo workspace = Repository();
        ActivityEntry entry = new() { Id = Guid.NewGuid(), StartedAt = DateTimeOffset.UtcNow, EndedAt = DateTimeOffset.UtcNow, Source = ActivitySource.Queue, Title = "A queued input with a title long enough to wrap onto a second line on a narrow screen", Text = "the input", Outcome = ActivityOutcome.Failed, Reason = "it broke", Report = "I tried.", CommitError = "no identity", Handoff = "from the session", Files = ["a/very/long/path/to/a/file/that/was/changed/by/the/session/that/was/brought/in.cs"], Notes = ["Tried again"], NeedsAttention = true };
        connection.Setup(x => x.GetActivity(workspace.Id, null, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ActivityPage { Entries = [entry], Older = "older" });

        (string[] tabs, string[] closed, string[] open, bool more, string[] problems) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            string[] tabs = [.. screen.Window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("tab") && button.IsEffectivelyVisible).Select(button => $"{button.Content}")];
            screen.Model.Active!.ShowActivityCommand.Execute(null);
            screen.Settle();
            ScrollViewer view = screen.Named<ScrollViewer>("ActivityView");
            string[] Texts() => [.. view.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && !string.IsNullOrEmpty(block.Text)).Select(block => block.Text!)];
            string[] closed = Texts();
            List<string> problems = [.. screen.Misplaced(view)];
            Button details = view.GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("activityDetails"));
            details.Command!.Execute(details.CommandParameter);
            screen.Settle();
            string[] open = Texts();
            problems.AddRange(screen.Misplaced(view));
            bool more = view.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible && Equals(button.Content, "Load More"));
            return (tabs, closed, open, more, problems.ToArray());
        });

        Assert.Equal(width < 600 ? ["Chat", "Files", "Script", "Activity", "History"] : ["Chat", "Script", "Activity", "History"], tabs);
        Assert.Contains("Failed", closed);
        Assert.Contains("Needs Attention", closed);
        Assert.DoesNotContain("the input", closed);
        Assert.All(new[] { "the input", "it broke", "I tried.", "Commit failed: no identity", "from the session", "Tried again" }, text => Assert.Contains(text, open));
        Assert.True(more);
        Assert.Empty(problems);
    }

    [Fact]
    public async Task NotifyButton_ShowsBesideTheTitleOfAWorkingWorkspaceAndFillsItsBellOnceOn()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });

        (bool whenReady, bool whenWorking, bool onBefore, bool onAfter, bool filled, double width, double right, double title) = await fixture.Run(() =>
        {
            HomeViewModel model = new(connection.Object, notifier: Mock.Of<IReadyNotifier>());
            model.Start().GetAwaiter().GetResult();
            Window window = new() { Width = 360, Height = 800, Content = new HomeView { DataContext = model } };
            window.Show();
            model.IsDrawerOpen = false;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            TouchButton button = window.GetVisualDescendants().OfType<TouchButton>().Single(found => found.Name == "NotifyButton");
            bool whenReady = button.IsEffectivelyVisible;
            connection.Raise(x => x.EventReceived += null, new RemoteEvent { Kind = RemoteEventKind.WorkingChanged, WorkspaceId = workspace.Id, Working = true });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            bool whenWorking = button.IsEffectivelyVisible;
            bool onBefore = button.Classes.Contains("on");
            button.Command!.Execute(button.CommandParameter);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Avalonia.Controls.Shapes.Path bell = button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
            bool onAfter = button.Classes.Contains("on");
            bool filled = bell.Fill is Avalonia.Media.ISolidColorBrush { Color.A: > 0 };
            double width = button.Bounds.Width;
            double right = Avalonia.VisualExtensions.TranslatePoint(button, new Avalonia.Point(button.Bounds.Width, 0), window)!.Value.X;
            double title = window.GetVisualDescendants().OfType<TextBlock>().Single(found => found.Name == "TitleText").Bounds.Width;
            window.Close();
            model.Dispose();
            return (whenReady, whenWorking, onBefore, onAfter, filled, width, right, title);
        });

        Assert.False(whenReady);
        Assert.True(whenWorking);
        Assert.False(onBefore);
        Assert.True(onAfter);
        Assert.True(filled);
        // On a narrow screen the whole button stays left of the two buttons at the right, beside a title that can still be read.
        Assert.Equal(34, width);
        Assert.InRange(right, 200, 360 - 76 - 8);
        Assert.True(title > 30, $"The title is {title} wide.");
    }

    [Fact]
    public async Task Resources_ShowInTheWorkspaceListAndInTheSectionOfBothSettingsScreens()
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        ResourceUsage taken = new() { Memory = 300 * 1024 * 1024, Cpu = 12, Processes = 1, Heaviest = [new ProcessUsage { Id = 5, Command = "dotnet build", Memory = 300 * 1024 * 1024, Cpu = 12 }] };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace], Busy = [workspace.Id] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings());
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment());
        connection.Setup(x => x.GetResources(It.IsAny<CancellationToken>())).ReturnsAsync(new ResourceReport { Supported = true, Workspaces = [new WorkspaceResources { Id = workspace.Id, Name = "app", IsWorking = true, Total = taken, Sessions = [new SessionResources { Id = workspace.Id, Name = "Main", IsWorking = true, Usage = taken }] }] });

        (string[] listed, string[] ofWorkspace, string[] ofAll, string[] expanded) = await fixture.Run(() =>
        {
            string[] Shown(Window window)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                return [.. window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty)];
            }

            HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            HomeView view = new() { DataContext = model };
            Window window = new() { Width = 1600, Height = 1000, Content = view };
            window.Show();
            model.IsDrawerOpen = true;
            string[] listed = Shown(window);
            model.IsDrawerOpen = false;
            model.Active!.ToggleSettingsCommand.Execute(null);
            model.SettingsTabs.Selected = "Status";
            string[] ofWorkspace = Shown(window);
            window.Close();
            model.Dispose();

            EnvironmentViewModel environment = new(connection.Object);
            environment.Resources.IsOnScreen = true;
            environment.Load().GetAwaiter().GetResult();
            Window global = new() { Width = 1600, Height = 1000, Content = new EnvironmentView { DataContext = environment } };
            global.Show();
            environment.Tabs.Selected = "Status";
            string[] ofAll = Shown(global);
            Button header = global.GetVisualDescendants().OfType<Button>().First(button => button.Name == "ResourceHeader" && button.IsEffectivelyVisible);
            header.Command!.Execute(header.CommandParameter);
            string[] expanded = Shown(global);
            global.Close();
            environment.Resources.IsOnScreen = false;
            return (listed, ofWorkspace, ofAll, expanded);
        });

        Assert.Contains("300 MB · 12% CPU", listed);
        Assert.Contains("Main", ofWorkspace);
        Assert.Contains("300 MB · 12% CPU · 1 process", ofWorkspace);
        Assert.Contains("dotnet build", ofWorkspace);
        Assert.Contains("app", ofAll);
        Assert.Contains("300 MB · 12% CPU · 1 process", ofAll);
        Assert.Contains("Server itself", ofAll);
        Assert.DoesNotContain("dotnet build", ofAll);
        Assert.Contains("dotnet build", expanded);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1600)]
    public async Task Settings_AreSortedIntoTabsOfWhichOneShowsWithoutClipping(int width)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { Descriptors = new Dictionary<string, string> { ["Model"] = "x" } });
        connection.Setup(x => x.GetUsage(AiService.ClaudeCode, It.IsAny<CancellationToken>())).ReturnsAsync(new UsageStatus { Service = AiService.ClaudeCode, Windows = [] });
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment());

        (List<string> ofWorkspace, List<string> ofServer, List<string> ofProviders, bool barFollows, List<string> problems, bool resources) = await fixture.Run(() =>
        {
            List<string> problems = [];

            List<string> Visit(Window window, SettingsTabsViewModel tabs, params string[] names)
            {
                List<string> shown = [];

                foreach (string name in names)
                {
                    tabs.Selected = name;
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    StackPanel[] panels = [.. window.GetVisualDescendants().OfType<StackPanel>().Where(panel => panel.Name?.EndsWith("Settings", StringComparison.Ordinal) == true && panel.IsEffectivelyVisible)];
                    shown.Add(string.Join(' ', panels.Select(panel => panel.Name)));

                    foreach (Control control in panels.SelectMany(panel => panel.GetVisualDescendants().OfType<Control>()).Where(control => control.IsEffectivelyVisible && control is Button or TextBox or ComboBox or NumericUpDown or CheckBox))
                    {
                        double left = Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(), window)!.Value.X;

                        if (left < 0 || left + control.Bounds.Width > width + 0.5 || control.Bounds.Width < 16 || control.Bounds.Width > 640)
                        {
                            problems.Add($"{name}: {control.GetType().Name} {control.Name} reaches from {left} to {left + control.Bounds.Width}");
                        }
                    }
                }

                return shown;
            }

            using HomeViewModel model = new(connection.Object);
            model.Start().GetAwaiter().GetResult();
            Window window = new() { Width = width, Height = 2400, Content = new HomeView { DataContext = model } };
            window.Show();
            model.IsDrawerOpen = false;
            model.Active!.ToggleSettingsCommand.Execute(null);

            for (int attempt = 0; attempt < 100 && model.Active.Settings.Details.Count == 0; attempt++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }

            List<string> ofWorkspace = Visit(window, model.SettingsTabs, "General", "Access", "Prompts", "Status");
            bool resources = model.Resources.IsExpanded;
            model.SettingsTabs.Selected = "General";
            resources &= !model.Resources.IsExpanded;
            window.Close();

            EnvironmentViewModel environment = new(connection.Object);
            environment.Load().GetAwaiter().GetResult();
            Window global = new() { Width = width, Height = 2400, Content = new EnvironmentView { DataContext = environment } };
            global.Show();
            List<string> ofServer = Visit(global, environment.Tabs, "General", "Prompts", "Providers", "System", "Status");
            resources &= environment.Resources.IsExpanded;
            environment.Tabs.Selected = "System";
            resources &= !environment.Resources.IsExpanded;
            List<string> ofProviders = [];
            Avalonia.Controls.Primitives.UniformGrid bar = global.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.UniformGrid>().Single(grid => grid.Name == "ProviderTabs");
            bool barFollows = !bar.IsEffectivelyVisible;
            environment.Tabs.Selected = "Providers";

            foreach (string name in new[] { "Claude", "Codex", "Copilot", "Local", "Images" })
            {
                environment.ProviderTabs.Selected = name;
                Visit(global, environment.Tabs, "Providers");
                ofProviders.Add(string.Join(' ', global.GetVisualDescendants().OfType<StackPanel>().Where(panel => panel.Name?.EndsWith("Provider", StringComparison.Ordinal) == true && panel.IsEffectivelyVisible).Select(panel => panel.Name)));
            }

            barFollows &= bar.IsEffectivelyVisible;
            global.Close();
            return (ofWorkspace, ofServer, ofProviders, barFollows, problems, resources);
        });

        Assert.Equal(["GeneralSettings", "AccessSettings", "PromptsSettings", "StatusSettings"], ofWorkspace);
        Assert.Equal(["GeneralSettings", "PromptsSettings", "ProvidersSettings", "SystemSettings", "StatusSettings"], ofServer);
        Assert.Equal(["ClaudeProvider", "CodexProvider", "CopilotProvider", "LocalProvider", "ImagesProvider"], ofProviders);
        Assert.True(barFollows);
        Assert.Empty(problems);
        Assert.True(resources);
    }

    // Shows a workspace whose files are these images, and opens one of them.
    private async Task<T> InAnImage<T>(int width, string name, Func<byte[]> data, Func<Screen, FilesViewModel, Func<string, Task>, Func<Func<bool>, bool>, T> actions)
    {
        WorkspaceInfo workspace = new() { Id = Guid.NewGuid(), Folder = "/work/app" };
        connection.Setup(x => x.ListWorkspaces(It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceCatalog { Groups = [], Workspaces = [workspace] });
        connection.Setup(x => x.GetSavedInputs(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        connection.Setup(x => x.GetHistory(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ChatHistory { Messages = [] });
        connection.Setup(x => x.GetGitStatus(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GitStatus { IsRepo = false });
        connection.Setup(x => x.ListFiles(workspace.Id, string.Empty, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceFiles { Path = string.Empty, Entries = [new FileEntry { Name = name, Path = name, IsFolder = false }] });
        string type = Path.GetExtension(name) switch { ".svg" => "image/svg+xml", ".gif" => "image/gif", _ => "image/png" };
        connection.Setup(x => x.ReadFile(workspace.Id, name, It.IsAny<CancellationToken>())).ReturnsAsync(() => new FileContent { Path = name, Text = string.Empty, Image = new FileImage { MediaType = type, Version = "1", Size = data().Length, Data = data() } });

        return await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            FilesViewModel files = screen.Model.Active!.Files;

            // Waits for what happens away from the screen's thread, such as decoding.
            bool Until(Func<bool> done)
            {
                for (int attempt = 0; attempt < 300 && !done(); attempt++)
                {
                    screen.Settle();
                    Thread.Sleep(10);
                }

                screen.Settle();
                return done();
            }

            Task Open(string path)
            {
                Until(() => files.Nodes.Any(node => node.Path == path));

                if (width < 600)
                {
                    screen.Model.Active!.ShowFilesCommand.Execute(null);
                }

                return files.Choose(files.Nodes.Single(node => node.Path == path));
            }

            return actions(screen, files, Open, Until);
        });
    }

    private void Click(Window window, Control control)
    {
        Avalonia.Point at = Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, Avalonia.Input.MouseButton.Left);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left);
    }

    private bool Shows(Screen screen, string name) => screen.Window.GetVisualDescendants().OfType<Control>().Any(control => control.Name == name && control.IsEffectivelyVisible);

    private bool ImageIsShown(Screen screen) => Shows(screen, "ImagePreview") && screen.Window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Name == "ImageInfo" && block.Text is { Length: > 0 });

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task HomeView_ShowsAnImageFittedWithItsSizeAndZoomsAndMovesIt(int width)
    {
        byte[] data = TestImages.Png(2000, 1000);

        await InAnImage(width, "wide.png", () => data, (screen, files, open, until) =>
        {
            _ = open("wide.png");
            Assert.True(until(() => ImageIsShown(screen)), "The picture never showed.");
            ImageView view = screen.Named<ImageView>("ImagePreview");
            ScrollViewer scroller = screen.Named<ScrollViewer>("ImageScroller");
            Border surface = screen.Named<Border>("ImageSurface");
            TextBlock info = screen.Named<TextBlock>("ImageInfo");
            double fit = scroller.Bounds.Width / 2000;

            // Fitted, with nothing to scroll, and in the middle.
            Assert.True(view.IsFitted);
            Assert.Equal(fit, view.Zoom, 3);
            Assert.InRange(surface.Bounds.Width, scroller.Bounds.Width - 1, scroller.Bounds.Width);
            Assert.InRange(surface.Bounds.Height, surface.Bounds.Width / 2 - 1, surface.Bounds.Width / 2 + 1);
            Avalonia.Point corner = Avalonia.VisualExtensions.TranslatePoint(surface, default, scroller)!.Value;
            Assert.InRange(corner.Y - (scroller.Bounds.Height - surface.Bounds.Height) / 2, -1, 1);
            Assert.Equal($"2000 × 1000 · {data.Length / 1024.0:0} KB · {Math.Round(fit * 100)}%", info.Text);
            Assert.False(Shows(screen, "ImageSourceToggle"));
            Assert.DoesNotContain(screen.Window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>(), toggle => toggle.IsEffectivelyVisible && $"{ToolTip.GetTip(toggle)}" is "Word wrap" or "Find (Ctrl+F)");
            TouchButton[] tools = [screen.Named<TouchButton>("ImageZoomOutButton"), screen.Named<TouchButton>("ImageZoomInButton"), screen.Named<TouchButton>("ImageActualSizeButton")];
            Assert.All(tools, tool => Assert.InRange(Avalonia.VisualExtensions.TranslatePoint(tool, new Avalonia.Point(tool.Bounds.Width, 0), screen.Window)!.Value.X, 1, width));

            Click(screen.Window, tools[1]);
            screen.Settle();
            Assert.False(view.IsFitted);
            Assert.Equal(fit * 1.25, view.Zoom, 3);
            Click(screen.Window, tools[0]);
            screen.Settle();
            Assert.Equal(fit, view.Zoom, 3);

            Click(screen.Window, tools[2]);
            screen.Settle();
            Assert.Equal((1, 2000.0), (view.Zoom, surface.Bounds.Width));
            Assert.EndsWith("· 100%", info.Text);
            Assert.True(scroller.Extent.Width >= 2000);
            // What was in the middle stays there.
            Assert.InRange(scroller.Offset.X - (2000 - scroller.Bounds.Width) / 2, -3, 3);

            // A mouse drags the picture along.
            Avalonia.Point middle = Avalonia.VisualExtensions.TranslatePoint(scroller, new Avalonia.Point(scroller.Bounds.Width / 2, scroller.Bounds.Height / 2), screen.Window)!.Value;
            Avalonia.Vector from = scroller.Offset;
            screen.Window.MouseDown(middle, Avalonia.Input.MouseButton.Left);
            screen.Window.MouseMove(middle + new Avalonia.Point(60, 40));
            screen.Window.MouseUp(middle + new Avalonia.Point(60, 40), Avalonia.Input.MouseButton.Left);
            screen.Settle();
            Assert.InRange(scroller.Offset.X - (from.X - 60), -1, 1);
            Avalonia.Vector dropped = scroller.Offset;
            screen.Window.MouseMove(middle);
            screen.Settle();
            Assert.Equal(dropped, scroller.Offset);

            Click(screen.Window, tools[2]);
            screen.Settle();
            Assert.True(view.IsFitted);
            Assert.Equal(default, scroller.Offset);

            // Ctrl with the wheel zooms around the pointer; the wheel alone does not zoom.
            Avalonia.Point pointer = middle + new Avalonia.Point(scroller.Bounds.Width / 4, 0);
            Avalonia.Point InPicture()
            {
                Avalonia.Point at = Avalonia.VisualExtensions.TranslatePoint(screen.Window, pointer, surface)!.Value;
                return new Avalonia.Point(at.X / view.Zoom, at.Y / view.Zoom);
            }

            screen.Window.MouseWheel(pointer, new Avalonia.Vector(0, 1));
            screen.Settle();
            Assert.True(view.IsFitted);

            for (int notch = 0; notch < 12; notch++)
            {
                screen.Window.MouseWheel(pointer, new Avalonia.Vector(0, 1), Avalonia.Input.RawInputModifiers.Control);
                screen.Settle();
            }

            Assert.Equal(Math.Min(16, fit * Math.Pow(1.25, 12)), view.Zoom, 3);
            Avalonia.Point under = InPicture();
            screen.Window.MouseWheel(pointer, new Avalonia.Vector(0, 1), Avalonia.Input.RawInputModifiers.Control);
            screen.Settle();
            Assert.InRange(InPicture().X - under.X, -3, 3);

            // No further than 16 times, and no smaller than a tenth or the fit.
            for (int notch = 0; notch < 60; notch++)
            {
                view.ZoomIn();
            }

            Assert.Equal(16, view.Zoom);

            for (int notch = 0; notch < 60; notch++)
            {
                view.ZoomOut();
            }

            Assert.Equal(Math.Min(fit, 0.1), view.Zoom, 3);

            // Two clicks in a row switch between the fit and the picture's own size.
            view.ToggleActualSize();
            view.ToggleActualSize();
            screen.Settle();
            Assert.True(view.IsFitted);
            Click(screen.Window, screen.Named<Panel>("ImageStage"));
            Click(screen.Window, screen.Named<Panel>("ImageStage"));
            screen.Settle();
            Assert.Equal(1, view.Zoom);
            return true;
        });
    }

    [Fact]
    public async Task HomeView_FollowsAPinchOnAnImageFromWhereTheFingersStarted()
    {
        byte[] data = TestImages.Png(400, 300);

        await InAnImage(360, "pinched.png", () => data, (screen, files, open, until) =>
        {
            _ = open("pinched.png");
            Assert.True(until(() => ImageIsShown(screen)));
            ImageView view = screen.Named<ImageView>("ImagePreview");
            Panel room = screen.Named<Panel>("ImageRoom");
            double fit = view.Zoom;
            Border surface = screen.Named<Border>("ImageSurface");
            Avalonia.Point fingers = new(room.Bounds.Width * 0.6, room.Bounds.Height * 0.55);
            void Pinch(double scale) => room.RaiseEvent(new Avalonia.Input.PinchEventArgs(scale, fingers) { RoutedEvent = Avalonia.Input.InputElement.PinchEvent });
            Avalonia.Point Under()
            {
                Avalonia.Point at = Avalonia.VisualExtensions.TranslatePoint(room, fingers, surface)!.Value;
                return new Avalonia.Point(at.X / view.Zoom, at.Y / view.Zoom);
            }
            Pinch(1.5);
            screen.Settle();
            Avalonia.Point held = Under();

            // A phone tells of each finger in turn, with nothing laid out in between.
            foreach (double scale in new[] { 2, 2.5, 3, 3.5, 4 })
            {
                Pinch(scale);
            }

            screen.Settle();
            Assert.Equal(fit * 4, view.Zoom, 3);
            Assert.InRange(Under().X - held.X, -2, 2);
            Pinch(2);
            screen.Settle();
            Assert.Equal(fit * 2, view.Zoom, 3);

            room.RaiseEvent(new Avalonia.Input.PinchEndedEventArgs { RoutedEvent = Avalonia.Input.InputElement.PinchEndedEvent });
            Pinch(2);
            screen.Settle();
            Assert.Equal(fit * 4, view.Zoom, 3);
            // The pinch is measured against what does not move as the picture zooms.
            Assert.Contains(room.GestureRecognizers, recognizer => recognizer is Avalonia.Input.PinchGestureRecognizer);
            Assert.DoesNotContain(room.GetVisualAncestors().OfType<ScrollViewer>(), ancestor => ancestor.Name == "ImageScroller");
            return true;
        });
    }

    [Fact]
    public async Task HomeView_NeverEnlargesASmallImageToFitItAndKeepsItsZoomWhenItChanges()
    {
        byte[] data = TestImages.Png(24, 24);
        string version = "1";

        await InAnImage(1280, "icon.png", () => data, (screen, files, open, until) =>
        {
            _ = open("icon.png");
            Assert.True(until(() => ImageIsShown(screen)));
            ImageView view = screen.Named<ImageView>("ImagePreview");
            Border surface = screen.Named<Border>("ImageSurface");
            Image picture = (Image)surface.Child!;
            Assert.Equal((1, 24.0, true), (view.Zoom, surface.Bounds.Width, view.IsFitted));
            Assert.Equal(Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality, Avalonia.Media.RenderOptions.GetBitmapInterpolationMode(picture));

            for (int press = 0; press < 5; press++)
            {
                view.ZoomIn();
            }

            double zoom = view.Zoom;
            // Enlarged pixels stay sharp.
            Assert.Equal(Avalonia.Media.Imaging.BitmapInterpolationMode.None, Avalonia.Media.RenderOptions.GetBitmapInterpolationMode(picture));

            // The same file with new content keeps how it is shown.
            view.File = new FileContent { Path = "icon.png", Text = string.Empty, Image = new FileImage { MediaType = "image/png", Version = version, Size = 5, Data = TestImages.Png(30, 24) } };
            Assert.True(until(() => screen.Named<TextBlock>("ImageInfo").Text!.StartsWith("30 × 24", StringComparison.Ordinal)));
            Assert.Equal(zoom, view.Zoom);

            // Another file starts fitted.
            view.File = new FileContent { Path = "other.png", Text = string.Empty, Image = new FileImage { MediaType = "image/png", Version = "1", Size = 5, Data = TestImages.Png(40, 24) } };
            Assert.True(until(() => screen.Named<TextBlock>("ImageInfo").Text!.StartsWith("40 × 24", StringComparison.Ordinal)));
            Assert.True(view.IsFitted);
            return true;
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ImageView_PlaysAnAnimationAsOftenAsItAsksToUntilItShowsNothing(byte repeats)
    {
        byte[] data = TestImages.AnimatedGif(repeats);

        // The dispatcher runs between the waits, which the timer of the animation needs.
        (string frames, int after, string? info) = await fixture.Dispatch(async () =>
        {
            ImageView view = new() { File = new FileContent { Path = "move.gif", Text = string.Empty, Image = new FileImage { MediaType = "image/gif", Version = "1", Size = data.Length, Data = data } } };
            Window window = new() { Width = 300, Height = 200, Content = view };
            window.Show();
            List<int> seen = [0];

            for (int attempt = 0; attempt < 150 && seen.Count < 6; attempt++)
            {
                await Task.Delay(10);

                if (view.ShownFrame != seen[^1])
                {
                    seen.Add(view.ShownFrame);
                }
            }

            int last = view.ShownFrame;
            view.File = null;
            await Task.Delay(150);
            string? text = view.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Name == "ImageInfo").Text;
            window.Close();
            return (string.Join(",", seen), last, text);
        });

        // One that plays twice stays on its last frame; one that never ends goes on.
        Assert.Equal(repeats == 0 ? "0,1,0,1,0,1" : "0,1,0,1", frames);
        Assert.Equal(1, after);
        Assert.Equal(string.Empty, info);
    }

    [Fact]
    public async Task HomeView_SaysWhyAnImageCannotBeShown()
    {
        byte[] data = [.. "GIF89a"u8, 1, 2, 3];

        await InAnImage(1280, "broken.gif", () => data, (screen, files, open, until) =>
        {
            _ = open("broken.gif");
            Assert.True(until(() => Shows(screen, "ImageProblem")));

            Assert.Equal("The image cannot be shown. The file is damaged or incomplete.", screen.Named<TextBlock>("ImageProblem").Text);
            Assert.Equal("9 B", screen.Named<TextBlock>("ImageInfo").Text);
            Assert.False(screen.Named<Border>("ImageSurface").IsEffectivelyVisible);
            return true;
        });
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task HomeView_SwitchesAnSvgBetweenItsPictureAndItsSource(int width)
    {
        byte[] data = TestImages.Svg(64);

        await InAnImage(width, "a-drawing-with-a-rather-long-file-name.svg", () => data, (screen, files, open, until) =>
        {
            _ = open("a-drawing-with-a-rather-long-file-name.svg");
            Assert.True(until(() => ImageIsShown(screen)));
            Assert.Equal($"64 × 64 · {data.Length} B · 100%", screen.Named<TextBlock>("ImageInfo").Text);
            Avalonia.Controls.Primitives.ToggleButton toggle = screen.Named<Avalonia.Controls.Primitives.ToggleButton>("ImageSourceToggle");
            Assert.InRange(Avalonia.VisualExtensions.TranslatePoint(toggle, new Avalonia.Point(toggle.Bounds.Width, 0), screen.Window)!.Value.X, 1, width);

            Click(screen.Window, toggle);
            screen.Settle();

            Assert.False(Shows(screen, "ImagePreview"));
            Assert.False(Shows(screen, "ImageZoomInButton"));
            Assert.Contains(screen.Window.GetVisualDescendants().OfType<ScrollSafeTextBlock>(), block => block.IsEffectivelyVisible && (block.Text ?? string.Concat(block.Inlines!.OfType<Run>().Select(run => run.Text))).Contains("<rect", StringComparison.Ordinal));

            Click(screen.Window, toggle);
            Assert.True(until(() => ImageIsShown(screen)));
            return true;
        });
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task SavedPromptSettings_AreEditedAddedDeletedAndTurnedOffInTheSettingsOfTheWorkspaceWithoutClipping(int width)
    {
        WorkspaceInfo workspace = Repository();
        string longName = "A saved prompt with a name far too long to fit the width of the settings it is shown in";
        SavedPrompt global = new() { Id = Guid.NewGuid(), Name = longName, Prompt = "a prompt that goes on and on, far past the width of any phone, so that it has to be trimmed" };
        SavedPrompt own = new() { Id = Guid.NewGuid(), Name = longName + " too", Prompt = "mine\nover two lines" };
        List<WorkspaceSettings> saved = [];
        connection.Setup(x => x.GetWorkspaceSettings(workspace.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new WorkspaceSettings { GlobalSavedPrompts = [global], SavedPrompts = [own] });
        connection.Setup(x => x.SetWorkspaceSettings(workspace.Id, It.IsAny<WorkspaceSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync((Guid _, WorkspaceSettings given, CancellationToken _) =>
        {
            saved.Add(given);
            return given;
        });

        (string[] problems, bool[] steps) = await fixture.Run(() =>
        {
            using Screen screen = new(connection.Object, width, width < 600 ? ClientLayout.Tabs : ClientLayout.Panels);
            screen.Window.Height = 2400;
            screen.Model.Active!.ToggleSettingsCommand.Execute(null);
            screen.Settle();
            screen.Model.SettingsTabs.Selected = "Prompts";
            screen.Settle();
            StackPanel section = screen.Named<StackPanel>("PromptsSettings");
            Wait(() => screen.Model.Active.Settings.SavedPrompts.Rows.Count == 1, 5000);
            screen.Settle();
            T[] All<T>(string name) where T : Control => [.. section.GetVisualDescendants().OfType<T>().Where(item => item.Name == name && item.IsEffectivelyVisible)];
            T One<T>(string name) where T : Control => All<T>(name).Single();
            void Tap(Control control)
            {
                control.BringIntoView();
                screen.Settle();
                Click(screen.Window, control);
                screen.Settle();
            }

            CheckBox offered = section.GetVisualDescendants().OfType<CheckBox>().Single(item => item.IsEffectivelyVisible);
            bool on = offered.IsChecked == true;
            List<string> problems = [.. screen.Misplaced(section)];
            bool closed = All<TextBox>("SavedPromptName").Length == 0;

            Tap(One<TouchButton>("SavedPromptHeader"));
            bool opens = One<TextBox>("SavedPromptName").Text == own.Name && One<TextBox>("SavedPromptText").Text == own.Prompt;
            problems.AddRange(screen.Misplaced(section));

            Tap(One<TouchButton>("DeletePromptButton"));
            bool asks = All<TouchButton>("ConfirmDeletePromptButton").Length == 1 && screen.Model.Active.Settings.SavedPrompts.Rows.Count == 1;
            problems.AddRange(screen.Misplaced(section));
            Tap(One<TouchButton>("ConfirmDeletePromptButton"));
            bool deleted = All<TouchButton>("SavedPromptHeader").Length == 0;

            Tap(One<TouchButton>("AddPromptButton"));
            One<TextBox>("SavedPromptName").Text = "Ship";
            One<TextBox>("SavedPromptText").Text = "ship it";
            screen.Settle();
            offered.IsChecked = false;
            screen.Settle();
            screen.Model.Active.ToggleSettingsCommand.Execute(null);
            Wait(() => saved.Count > 0, 5000);
            return (problems.ToArray(), new[] { on, closed, opens, asks, deleted });
        });

        Assert.Empty(problems);
        Assert.Equal([true, true, true, true, true], steps);
        WorkspaceSettings sent = Assert.Single(saved);
        Assert.Equal([("Ship", "ship it")], sent.SavedPrompts.Select(prompt => (prompt.Name, prompt.Prompt)));
        Assert.Equal([global.Id], sent.DisabledPrompts);
    }

    [Theory]
    [InlineData(360)]
    [InlineData(1280)]
    public async Task SavedPromptSettings_AreEditedInTheGlobalSettingsWithoutClipping(int width)
    {
        SavedPrompt global = new() { Id = Guid.NewGuid(), Name = "A saved prompt with a name far too long to fit the width of the settings it is shown in", Prompt = "text" };
        List<AiEnvironment> saved = [];
        connection.Setup(x => x.GetAiEnvironment(It.IsAny<CancellationToken>())).ReturnsAsync(new AiEnvironment { SavedPrompts = [global] });
        connection.Setup(x => x.SetAiEnvironment(It.IsAny<AiEnvironment>(), It.IsAny<CancellationToken>())).ReturnsAsync((AiEnvironment given, CancellationToken _) =>
        {
            saved.Add(given);
            return given;
        });

        (string[] problems, bool shown) = await fixture.Run(() =>
        {
            EnvironmentViewModel model = new(connection.Object);
            model.Load().GetAwaiter().GetResult();
            Window window = new() { Width = width, Height = 1600, Content = new EnvironmentView { DataContext = model } };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            model.Tabs.Selected = "Prompts";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            StackPanel section = window.GetVisualDescendants().OfType<StackPanel>().Single(item => item.Name == "PromptsSettings");
            Wait(() => section.GetVisualDescendants().OfType<TouchButton>().Any(button => button.Name == "SavedPromptHeader" && button.IsEffectivelyVisible), 5000);
            model.SavedPrompts.Rows[0].IsExpanded = true;
            model.SavedPrompts.AddCommand.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            TextBox[] names = [.. section.GetVisualDescendants().OfType<TextBox>().Where(box => box.Name == "SavedPromptName" && box.IsEffectivelyVisible)];
            names[1].Text = "Ship";
            section.GetVisualDescendants().OfType<TextBox>().Where(box => box.Name == "SavedPromptText" && box.IsEffectivelyVisible).Last().Text = "ship it";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            List<string> problems = [];

            foreach (Control control in section.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible && control is Button or TextBox))
            {
                double left = Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(), window)!.Value.X;

                if (left < 0 || left + control.Bounds.Width > width + 0.5)
                {
                    problems.Add($"{control.Name} reaches from {left} to {left + control.Bounds.Width}");
                }
            }

            model.CloseCommand.Execute(null);
            Wait(() => saved.Count > 0, 5000);
            window.Close();
            return (problems.ToArray(), names.Length == 2 && names[0].Text == global.Name);
        });

        Assert.Empty(problems);
        Assert.True(shown);
        Assert.Equal([global.Name, "Ship"], Assert.Single(saved).SavedPrompts.Select(prompt => prompt.Name));
    }

    private sealed class Screen : IDisposable
    {
        public Screen(IServerConnection connection, int width, ClientLayout layout = ClientLayout.Panels, IVoiceRecorder? recorder = null)
        {
            Model = new(connection, layout, null, null, null, null, null, recorder);
            Model.Start().GetAwaiter().GetResult();
            Window = new() { Width = width, Height = 800, Content = new HomeView { DataContext = Model } };
            Window.Show();
            Model.IsDrawerOpen = false;
            Settle();
        }

        public HomeViewModel Model { get; }

        public Window Window { get; }

        public void Settle()
        {
            for (int pass = 0; pass < 3; pass++)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Window.UpdateLayout();
            }
        }

        public T Named<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>().Single(found => found.Name == name);

        // What can be seen of the controls under a root that reaches past it, is squeezed or lies over another.
        public string[] Misplaced(Control root)
        {
            List<string> problems = [];
            List<(Control Control, Avalonia.Rect Area)> buttons = [];

            foreach (Control control in root.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible && control is Button or TextBlock or TextBox or ComboBox or NumericUpDown && !control.GetVisualAncestors().TakeWhile(ancestor => ancestor != root).Any(ancestor => ancestor is Button or TextBox or ComboBox or NumericUpDown or TimePicker or Avalonia.Controls.Primitives.ScrollBar)))
            {
                Avalonia.Point corner = Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(), root)!.Value;
                Avalonia.Rect area = new(corner, control.Bounds.Size);

                // What is scrolled out of view lies over nothing.
                foreach (ScrollViewer scroller in control.GetVisualAncestors().OfType<ScrollViewer>())
                {
                    Avalonia.Rect view = new(Avalonia.VisualExtensions.TranslatePoint(scroller, new Avalonia.Point(), root)!.Value, scroller.Bounds.Size);
                    area = new Avalonia.Rect(area.Left, Math.Max(area.Top, view.Top), area.Width, Math.Max(0, Math.Min(area.Bottom, view.Bottom) - Math.Max(area.Top, view.Top)));
                }

                if (area.Height < 1)
                {
                    continue;
                }

                string name = control.Name ?? (control as Button)?.Content as string ?? (control as TextBlock)?.Text ?? control.GetType().Name;

                if (area.Left < -0.5 || area.Right > root.Bounds.Width + 0.5)
                {
                    problems.Add($"{name} reaches from {area.Left:0} to {area.Right:0} of {root.Bounds.Width:0}");
                }

                if (control is Button button)
                {
                    if (button.Content is string text && button.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault() is { } written && (written.Bounds.Width > button.Bounds.Width + 0.5 || written.DesiredSize.Width > written.Bounds.Width + written.Margin.Left + written.Margin.Right + 1))
                    {
                        problems.Add($"{text} does not fit its button of {button.Bounds.Width:0}: it takes {written.DesiredSize.Width:0} and has {written.Bounds.Width:0}");
                    }

                    if (area.Width < 1 || area.Height < 1)
                    {
                        problems.Add($"{name} has no size");
                    }

                    foreach ((Control other, Avalonia.Rect taken) in buttons)
                    {
                        Avalonia.Rect shared = taken.Intersect(area);

                        if (shared.Width > 1 && shared.Height > 1)
                        {
                            problems.Add($"{name} lies over {other.Name ?? (other as Button)?.Content}");
                        }
                    }

                    buttons.Add((button, area));
                }
            }

            return [.. problems];
        }

        public void Dispose()
        {
            Window.Close();
            Model.Dispose();
        }
    }
}
