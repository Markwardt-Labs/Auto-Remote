namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The Home screen.
/// </summary>
public sealed partial class HomeView : UserControl
{
    private static FileNode? NodeOf(object? source) => (source as StyledElement)?.DataContext as FileNode;

    /// <summary>
    /// Initializes a new instance of the <see cref="HomeView" /> class.
    /// </summary>
    public HomeView()
    {
        InitializeComponent();
        this.FindControl<Grid>("DrawerLists")!.AddHandler(ContextRequestedEvent, OnEntryMenuRequested);
        AddHandler(Avalonia.Input.InputElement.PointerPressedEvent, OnFilePointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(Avalonia.Input.InputElement.PointerPressedEvent, OnFileHoldStart, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(Avalonia.Input.InputElement.PointerMovedEvent, OnFileHoldMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(Avalonia.Input.InputElement.PointerReleasedEvent, OnFileHoldEnd, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        this.FindControl<ScrollViewer>("MessageScroller")?.AddHandler(Avalonia.Input.InputElement.PointerWheelChangedEvent, OnMessagesWheel, Avalonia.Interactivity.RoutingStrategies.Bubble, true);
        this.FindControl<TextBox>("ChatInput")?.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, OnChatKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        this.FindControl<TextBox>("SendOptionsPromptText")?.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, OnSendOptionsKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        if (this.FindControl<TextBox>("ChatInput") is { } chatInput)
        {
            chatUndo = new ChunkedUndo(chatInput);
        }

        AddHandler(Avalonia.Input.InputElement.KeyDownEvent, OnPromptKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        if (this.FindControl<Border>("PromptOverlay") is { } overlay && this.FindControl<TextBox>("PromptInput") is { } prompt)
        {
            overlay.PropertyChanged += (_, args) =>
            {
                if (args.Property == Visual.IsVisibleProperty && overlay.IsVisible)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (prompt.IsEffectivelyVisible)
                        {
                            prompt.Focus();
                            prompt.SelectAll();
                        }
                    }, Avalonia.Threading.DispatcherPriority.Background);
                }
            };
        }

        if (this.FindControl<Border>("SessionDialogOverlay") is { } asking && this.FindControl<TextBox>("SessionName") is { } named && this.FindControl<Border>("SessionDialogCard") is { } dialogCard)
        {
            // The dialog takes the keyboard: its name, or where there is none itself, so that Enter confirms nothing.
            asking.PropertyChanged += (_, args) =>
            {
                if (args.Property == Visual.IsVisibleProperty && asking.IsVisible)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (named.IsEffectivelyVisible)
                        {
                            named.Focus();
                            named.SelectAll();
                        }
                        else
                        {
                            dialogCard.Focus();
                        }
                    }, Avalonia.Threading.DispatcherPriority.Background);
                }
                else if (args.Property == Visual.IsVisibleProperty)
                {
                    // Closing it leaves the keyboard nowhere again, and Escape has to reach the list it was opened from.
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (this.FindControl<Border>("SessionCard") is { IsEffectivelyVisible: true } list)
                        {
                            list.Focus();
                        }
                    }, Avalonia.Threading.DispatcherPriority.Background);
                }
            };
        }

        if (this.FindControl<Grid>("SendOptionsPanel") is { } sendOptions && this.FindControl<Border>("SendOptionsCard") is { } optionsCard && this.FindControl<TextBox>("ChatInput") is { } messageBox)
        {
            bool typing = false;
            // It takes the keyboard, so that Enter and Escape are about it and nothing is typed behind it. The message box gets it back if it had it.
            sendOptions.PropertyChanged += (_, args) =>
            {
                if (args.Property != Visual.IsVisibleProperty)
                {
                    return;
                }

                if (sendOptions.IsVisible)
                {
                    typing = messageBox.IsFocused;
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => optionsCard.Focus(), Avalonia.Threading.DispatcherPriority.Background);
                }
                else if (typing)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => messageBox.Focus(), Avalonia.Threading.DispatcherPriority.Background);
                }
            };
        }

        if (this.FindControl<Grid>("CombinePromptsPanel") is { } combiner && this.FindControl<Border>("CombinePromptsCard") is { } combinerCard)
        {
            // It takes the keyboard as Send Options does, in place of the list of saved prompts if that is open.
            combiner.PropertyChanged += (_, args) =>
            {
                if (args.Property == Visual.IsVisibleProperty && combiner.IsVisible)
                {
                    this.FindControl<TouchButton>("SavedPromptsButton")?.Flyout?.Hide();
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => combinerCard.Focus(), Avalonia.Threading.DispatcherPriority.Background);
                }
            };
        }

        if (this.FindControl<Grid>("PromptEditorPanel") is { } promptEditor && this.FindControl<Border>("PromptEditorCard") is { } promptEditorCard)
        {
            // It takes the keyboard from what it is opened over, which gets it back, so that Enter and Escape are about what is on top.
            promptEditor.PropertyChanged += (_, args) =>
            {
                if (args.Property != Visual.IsVisibleProperty)
                {
                    return;
                }

                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    Border? under = promptEditor.IsVisible ? promptEditorCard
                        : new[] { "SendOptionsCard", "LoopEditorCard" }.Select(name => this.FindControl<Border>(name)).FirstOrDefault(card => card is { IsEffectivelyVisible: true });
                    under?.Focus();
                }, Avalonia.Threading.DispatcherPriority.Background);
            };
        }

        if (this.FindControl<Grid>("LoopEditorPanel") is { } loopEditor && this.FindControl<Border>("LoopEditorCard") is { } loopCard)
        {
            // It takes the keyboard as Send Options does, but not its prompt, which would raise the keyboard of a phone before anything is to be typed.
            loopEditor.PropertyChanged += (_, args) =>
            {
                if (args.Property == Visual.IsVisibleProperty && loopEditor.IsVisible)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => loopCard.Focus(), Avalonia.Threading.DispatcherPriority.Background);
                }
            };
        }

        if (this.FindControl<Border>("TaskDetailOverlay") is { } taskDetail)
        {
            // It takes the keyboard, so that Escape closes it.
            taskDetail.PropertyChanged += (_, args) =>
            {
                if (args.Property == Visual.IsVisibleProperty && taskDetail.IsVisible)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => taskDetail.Focus(), Avalonia.Threading.DispatcherPriority.Background);
                }
            };
        }

        if (this.FindControl<Grid>("SessionList") is { } sessionList && this.FindControl<Border>("SessionCard") is { } card)
        {
            // Opening it leaves the keyboard nowhere, since the title is held back while it is clicked, and Escape has to reach it.
            sessionList.PropertyChanged += (_, args) =>
            {
                if (args.Property == Visual.IsVisibleProperty && sessionList.IsVisible)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => card.Focus(), Avalonia.Threading.DispatcherPriority.Background);
                }
            };
        }

        if (this.FindControl<TouchButton>("SavedPromptsButton") is { Flyout: { } promptList } promptsButton)
        {
            // The list goes once a prompt is picked, and with the workspace it lists.
            PromptPickerViewModel? picker = null;
            promptsButton.DataContextChanged += (_, _) =>
            {
                if (picker is not null)
                {
                    picker.Picked -= promptList.Hide;
                }

                promptList.Hide();
                picker = promptsButton.DataContext as PromptPickerViewModel;

                if (picker is not null)
                {
                    picker.Picked += promptList.Hide;
                }
            };
        }

        if (this.FindControl<TouchButton>("LimitPauseIndicatorButton") is { Flyout: { } pauseOptions } pauseIndicator)
        {
            // What it offers goes once the pause ends, which takes the indicator with it.
            pauseIndicator.PropertyChanged += (_, args) =>
            {
                if (args.Property == Visual.IsVisibleProperty && !pauseIndicator.IsVisible)
                {
                    pauseOptions.Hide();
                }
            };
        }

        if (this.FindControl<ListBox>("DrawerList") is { } drawer)
        {
            // The highlight belongs to the whole row, which only the item's container covers; a row that changes is a new item, so preparing it is enough.
            drawer.ContainerPrepared += (_, args) => args.Container.Classes.Set("working", drawer.Items[args.Index] is DrawerEntry { IsWorking: true });
        }

        if (this.FindControl<Grid>("DrawerLists") is { } lists && this.FindControl<DockPanel>("TopSections") is { } top)
        {
            // The sections above the tree take what they need of the room for the lists, up to most of it, which leaves the rest to the tree.
            lists.SizeChanged += (_, args) => top.MaxHeight = args.NewSize.Height * 0.6;
        }

        if (this.FindControl<TextBox>("ChatInput") is { } input)
        {
            input.TextChanged += (_, _) => OnChatTextChanged();
        }

        if (this.FindControl<Grid>("ChatGrid") is { } grid)
        {
            grid.RowDefinitions[2].PropertyChanged += (_, args) =>
            {
                if (!fitting && args.Property == RowDefinition.HeightProperty)
                {
                    restoreHeight = null;
                }
            };
        }
    }

    private readonly double holdSlop = 10;

    private ChunkedUndo? chatUndo;

    private CancellationTokenSource? fileHold;

    private Avalonia.Point holdStart;

    private bool held;


    private Task<bool>? olderRead;

    private bool jumping;

    private Control? anchor;

    private double anchorContent;

    private int anchorIndex;

    private readonly List<(ChatMessage Message, double Top)> onScreen = [];

    private List<(ChatMessage Message, double Top)>? returning;

    private int returnAttempts;

    private bool laidOutHooked;

    private bool fitting;

    private MenuFlyout? entryMenu;

    private ChatViewModel? followed;

    private double? restoreHeight;

    private HomeViewModel? home;

    private bool revealFocused;

    /// <summary>
    /// Gets or sets how long a finger has to stay on a script or task file of the file system on mobile before it is run.
    /// </summary>
    internal TimeSpan FileHoldDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Gets a value indicating whether a jump back to an input is under way, which may be reading older messages; the button does nothing meanwhile.
    /// </summary>
    internal bool IsJumping => jumping;

    /// <summary>
    /// Gets the menu last offered for a row of the drawer, or <see langword="null" /> before one was.
    /// </summary>
    internal MenuFlyout? EntryMenu => entryMenu;

    private ChatViewModel? Chat => (DataContext as HomeViewModel)?.Active?.Chat;

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs args)
    {
        base.OnDataContextChanged(args);

        if (home is not null)
        {
            home.PropertyChanged -= OnHomeChanged;
        }

        home = DataContext as HomeViewModel;
        revealFocused = home is not null;

        if (home is not null)
        {
            home.AfterSelection = action => Dispatcher.UIThread.Post(action);
            home.PropertyChanged += OnHomeChanged;
            RevealFocused();
        }

        if (DataContext is HomeViewModel { IsDesktop: true } && this.FindControl<Grid>("ChatGrid") is { } grid && this.FindControl<TextBox>("ChatInput") is { } input)
        {
            fitting = true;
            grid.RowDefinitions[2].Height = new GridLength(120);
            fitting = false;
            grid.RowDefinitions[2].MinHeight = 60;
            input.MaxHeight = double.PositiveInfinity;
        }
    }

    private void OnHomeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        revealFocused |= args.PropertyName == nameof(HomeViewModel.Selected);

        if (args.PropertyName is nameof(HomeViewModel.Selected) or nameof(HomeViewModel.IsDrawerOpen))
        {
            RevealFocused();
        }
    }

    // The drawer's list stays where the user scrolled it, so it is only brought to the focused workspace once after the focus moved, when it can be seen.
    private void RevealFocused() => Dispatcher.UIThread.Post(
        () =>
        {
            if (revealFocused && home is { IsDrawerOpen: true, SelectedEntry: { } entry } && this.FindControl<ListBox>("DrawerList") is { } drawer)
            {
                revealFocused = false;
                drawer.ScrollIntoView(entry);
            }
        },
        DispatcherPriority.Loaded);

    private void OnChatTextChanged()
    {
        if (DataContext is not HomeViewModel { IsDesktop: true } || this.FindControl<Grid>("ChatGrid") is not { } grid || this.FindControl<TextBox>("ChatInput") is not { } input)
        {
            return;
        }

        if (string.IsNullOrEmpty(input.Text))
        {
            if (restoreHeight is { } height)
            {
                SetChatHeight(grid.RowDefinitions[2], height);
                restoreHeight = null;
            }

            return;
        }

        Dispatcher.UIThread.Post(GrowChatInput, DispatcherPriority.Loaded);
    }

    private void GrowChatInput()
    {
        if (this.FindControl<Grid>("ChatGrid") is not { } grid || this.FindControl<TextBox>("ChatInput") is not { } input || input.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is not { } scroller)
        {
            return;
        }

        RowDefinition row = grid.RowDefinitions[2];
        double current = row.ActualHeight;
        double target = Math.Min(current + scroller.Extent.Height - scroller.Viewport.Height, Math.Max(current, grid.Bounds.Height - 120));

        if (scroller.Extent.Height - scroller.Viewport.Height > 1 && target > current + 0.5)
        {
            restoreHeight ??= current;
            SetChatHeight(row, target);
        }
    }

    private void SetChatHeight(RowDefinition row, double height)
    {
        fitting = true;
        row.Height = new GridLength(height);
        fitting = false;
    }

    // A file that cannot be read must not take the app down, which an exception out of the click would.
    private async Task AttachFile(IAttaching target, Avalonia.Platform.Storage.IStorageFile file)
    {
        try
        {
            await using Stream stream = await file.OpenReadAsync();
            using MemoryStream buffer = new();
            byte[] block = new byte[81920];

            while (buffer.Length <= target.MaxAttachment && await stream.ReadAsync(block) is int read and > 0)
            {
                buffer.Write(block, 0, read);
            }

            target.Attach(file.Name, buffer.ToArray());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            target.FailAttachment(exception.Message);
        }
    }

    private async void OnAttachClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (Chat is { } chat)
        {
            await PickFiles(chat);
        }
    }

    private async void OnPanelAttach(object? sender, EventArgs args)
    {
        if ((sender as Control)?.DataContext is IAttaching panel)
        {
            await PickFiles(panel);
        }
    }

    private async Task PickFiles(IAttaching target)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        IReadOnlyList<Avalonia.Platform.Storage.IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { AllowMultiple = true, Title = "Attach files" });

        foreach (Avalonia.Platform.Storage.IStorageFile file in files)
        {
            await AttachFile(target, file);
        }
    }

    private void OnChatKeyDown(object? sender, Avalonia.Input.KeyEventArgs args)
    {
        bool withCommandKey = (args.KeyModifiers & (Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Meta)) != 0 && (args.KeyModifiers & Avalonia.Input.KeyModifiers.Alt) == 0;
        bool shifted = (args.KeyModifiers & Avalonia.Input.KeyModifiers.Shift) != 0;

        if (chatUndo is not null && withCommandKey && (args.Key == Avalonia.Input.Key.Y && !shifted || args.Key == Avalonia.Input.Key.Z))
        {
            args.Handled = true;

            if (args.Key == Avalonia.Input.Key.Z && !shifted)
            {
                chatUndo.Undo();
            }
            else
            {
                chatUndo.Redo();
            }

            return;
        }

        if (args.Key == Avalonia.Input.Key.Enter && args.KeyModifiers is Avalonia.Input.KeyModifiers.Shift or Avalonia.Input.KeyModifiers.Alt)
        {
            args.Handled = true;

            // Shift+Enter is the send button; Alt+Enter queues, as Send Options does for Queue when nothing is changed.
            if ((DataContext as HomeViewModel)?.Active is { } active && (args.KeyModifiers == Avalonia.Input.KeyModifiers.Shift ? active.SubmitCommand : active.Chat.QueueCommand) is { } command && command.CanExecute(null))
            {
                command.Execute(null);
            }

            return;
        }

        if (TextBox.PasteGesture?.Matches(args) == true)
        {
            args.Handled = true;

            if (Chat is { } chat)
            {
                _ = Paste(sender as TextBox, chat);
            }
        }
    }

    private void OnSendOptionsKeyDown(object? sender, Avalonia.Input.KeyEventArgs args)
    {
        if (TextBox.PasteGesture?.Matches(args) == true && (DataContext as HomeViewModel)?.Active?.SendOptions is { } options)
        {
            args.Handled = true;
            _ = Paste(sender as TextBox, options);
        }
    }

    private async Task Paste(TextBox? box, IAttaching target)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        using Avalonia.Media.Imaging.Bitmap? bitmap = await clipboard.TryGetBitmapAsync();

        if (bitmap is not null)
        {
            using MemoryStream png = new();
            bitmap.Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            target.Attach("pasted-image.png", png.ToArray());
            return;
        }

        Avalonia.Platform.Storage.IStorageItem[]? items = await clipboard.TryGetFilesAsync();

        if (items is { Length: > 0 })
        {
            foreach (Avalonia.Platform.Storage.IStorageItem item in items)
            {
                if (item is Avalonia.Platform.Storage.IStorageFile file)
                {
                    await AttachFile(target, file);
                }
            }

            return;
        }

        box?.Paste();
    }

    private void OnCommitMenuOpening(object? sender, System.ComponentModel.CancelEventArgs args)
    {
        if (sender is Control { DataContext: GitCommitViewModel { CanCheckout: false } })
        {
            args.Cancel = true;
        }
    }

    private void OnRefMenuOpening(object? sender, System.ComponentModel.CancelEventArgs args)
    {
        if (sender is Control { DataContext: GitRefViewModel { HasMenu: false } })
        {
            args.Cancel = true;
        }
    }

    private bool SessionKey(HomeViewModel home, Avalonia.Input.Key key)
    {
        if (home.Sessions.IsPrompting)
        {
            if (key == Avalonia.Input.Key.Escape)
            {
                home.Sessions.DismissCommand.Execute(null);
                return true;
            }

            // Enter takes a name only; what cannot be undone is confirmed with its button.
            if (key == Avalonia.Input.Key.Enter && home.Sessions.NeedsName && this.FindControl<TextBox>("SessionName") is { IsFocused: true })
            {
                home.Sessions.ConfirmCommand.Execute(null);
                return true;
            }

            return false;
        }

        if (key == Avalonia.Input.Key.Escape && home.Sessions.HasTask)
        {
            home.Sessions.CloseTask();
            return true;
        }

        if (key != Avalonia.Input.Key.Escape || !home.Sessions.IsOpen)
        {
            return false;
        }

        home.Sessions.IsOpen = false;
        return true;
    }

    private bool NameKey(HomeViewModel home, object? source)
    {
        if (source is not TextBox)
        {
            return false;
        }

        AsyncCommand? submit = home.EditMode switch
        {
            EditMode.RenameWorkspace => home.ConfirmRenameCommand,
            EditMode.NewGroup => home.ConfirmNewGroupCommand,
            EditMode.RenameGroup => home.ConfirmRenameGroupCommand,
            _ => null
        };
        submit?.Execute(null);
        return submit is not null;
    }

    // Enter goes ahead with what a listing of prompts, Send Options or the loop editor shows and Escape leaves it. A list or picker that is open over it keeps both, as the button that leaves keeps Enter, and a box with lines on a phone, whose keyboard has no other way to start a new one.
    private bool SubmissionKey(HomeViewModel home, Avalonia.Input.KeyEventArgs args)
    {
        (ICommand confirm, ICommand cancel, string card, string leaving)? shown = home.Active switch
        {
            { PromptEditor: { IsOpen: true } edited } => (edited.ConfirmCommand, edited.CancelCommand, "PromptEditorCard", "PromptListingCancel"),
            { SendOptions: { IsOpen: true } options } => (options.ConfirmCommand, options.CancelCommand, "SendOptionsCard", "SendOptionsCancel"),
            { PromptCombiner: { IsOpen: true } combined } => (combined.ConfirmCommand, combined.CancelCommand, "CombinePromptsCard", "PromptListingCancel"),
            { LoopEditor: { IsOpen: true } editor } => (editor.SaveCommand, editor.CloseCommand, "LoopEditorCard", "LoopEditorClose"),
            _ => null
        };

        if (shown is not { } panel || args.Source is Visual source && source != this && !this.IsVisualAncestorOf(source) || this.FindControl<Border>(panel.card) is not { } holder)
        {
            return false;
        }

        if (args.Key == Avalonia.Input.Key.Escape)
        {
            panel.cancel.Execute(null);
            return true;
        }

        // The buttons that name and edit the parts of a prompt keep Enter too, which is never to go ahead with what they are about.
        if (args.Key != Avalonia.Input.Key.Enter || args.Source is Control control && (control.Name == panel.leaving || control.Name is "PromptLabel" or "EditPromptButton") || !home.IsDesktop && args.Source is TextBox { AcceptsReturn: true })
        {
            return false;
        }

        // Leaving a field has it take what was typed into it.
        holder.Focus();

        if (panel.confirm.CanExecute(null))
        {
            panel.confirm.Execute(null);
        }

        return true;
    }

    private void OnPromptKeyDown(object? sender, Avalonia.Input.KeyEventArgs args)
    {
        if (DataContext is HomeViewModel sending && args.KeyModifiers == Avalonia.Input.KeyModifiers.None && SubmissionKey(sending, args))
        {
            args.Handled = true;
            return;
        }

        if (DataContext is HomeViewModel shown && args.KeyModifiers == Avalonia.Input.KeyModifiers.None && (SessionKey(shown, args.Key) || args.Key == Avalonia.Input.Key.Enter && shown.IsEditing && NameKey(shown, args.Source)))
        {
            args.Handled = true;
            return;
        }

        if (DataContext is HomeViewModel { IsEditing: true } home && args.Key == Avalonia.Input.Key.Escape && args.KeyModifiers == Avalonia.Input.KeyModifiers.None)
        {
            home.CancelEditCommand.Execute(null);
            args.Handled = true;
            return;
        }

        if (DataContext is not HomeViewModel { Active.Git: { IsPrompting: true } git } || args.KeyModifiers != Avalonia.Input.KeyModifiers.None)
        {
            return;
        }

        if (args.Key == Avalonia.Input.Key.Escape)
        {
            git.CancelCommand.Execute(null);
            args.Handled = true;
        }
        else if (args.Key == Avalonia.Input.Key.Enter && git.SubmitsOnEnter)
        {
            git.ConfirmCommand.Execute(null);
            args.Handled = true;
        }
    }

    private void OnFileTapped(object? sender, Avalonia.Input.TappedEventArgs args)
    {
        if (held)
        {
            held = false;
            return;
        }

        if (sender is TreeView { DataContext: FilesViewModel files } && NodeOf(args.Source) is { } node)
        {
            _ = files.Choose(node);
        }
    }

    private void OnFileDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs args)
    {
        if (sender is TreeView { DataContext: FilesViewModel files } && NodeOf(args.Source) is { } node)
        {
            if (node.IsFolder)
            {
                if (files.ShowNavigation)
                {
                    _ = files.Enter(node);
                }
            }
            else if (!files.ShowNavigation)
            {
                files.Run(node);
            }
        }
    }

    private void OnFileHoldStart(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        EndFileHold();
        held = false;

        if (args.Pointer.Type == Avalonia.Input.PointerType.Touch && DataContext is HomeViewModel { IsDesktop: false, Active.Files: { } files } && NodeOf(args.Source) is { IsRunnable: true } node)
        {
            holdStart = args.GetPosition(this);
            CancellationTokenSource source = new();
            fileHold = source;
            _ = RunAfterHold(files, node, source.Token);
        }
    }

    private async Task RunAfterHold(FilesViewModel files, FileNode node, CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(FileHoldDelay, cancellation);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        fileHold = null;
        held = true;
        files.Run(node);
    }

    private void OnFileHoldMoved(object? sender, Avalonia.Input.PointerEventArgs args)
    {
        if (fileHold is not null && (Math.Abs(args.GetPosition(this).X - holdStart.X) > holdSlop || Math.Abs(args.GetPosition(this).Y - holdStart.Y) > holdSlop))
        {
            EndFileHold();
        }
    }

    private void OnFileHoldEnd(object? sender, Avalonia.Input.PointerReleasedEventArgs args) => EndFileHold();

    private void EndFileHold()
    {
        fileHold?.Cancel();
        fileHold = null;
    }

    private void OnFilePointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        if (NodeOf(args.Source) is not null && args.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            args.Handled = true;
        }
    }

    // A right click, the menu key or a held finger on a row of the drawer offers what can be done with what it shows.
    private void OnEntryMenuRequested(object? sender, Avalonia.Input.ContextRequestedEventArgs args)
    {
        if (DataContext is not HomeViewModel home || args.Source is not Control { DataContext: DrawerEntry entry } source || !home.OffersActions(entry))
        {
            return;
        }

        entryMenu?.Hide();
        entryMenu = new MenuFlyout
        {
            Items =
            {
                new MenuItem { Header = "Rename", Command = home.BeginRenameEntryCommand, CommandParameter = entry, IsVisible = entry.ShowRename, IsEnabled = entry.CanRename },
                new MenuItem { Header = "Move Up", Command = home.ShiftGroupUpCommand, CommandParameter = entry.Group, IsVisible = entry.IsGroup },
                new MenuItem { Header = "Move Down", Command = home.ShiftGroupDownCommand, CommandParameter = entry.Group, IsVisible = entry.IsGroup },
                new MenuItem { Header = "Move to Group", Command = home.BeginMoveEntryCommand, CommandParameter = entry },
                new MenuItem { Header = "Delete", Command = home.BeginDeleteEntryCommand, CommandParameter = entry, IsEnabled = entry.CanDelete }
            }
        };
        entryMenu.ShowAt(source.FindAncestorOfType<ListBoxItem>(true) as Control ?? source.FindAncestorOfType<TouchButton>(true) ?? source, true);
        args.Handled = true;
    }

    private void OnFileMenuOpening(object? sender, System.ComponentModel.CancelEventArgs args)
    {
        if (DataContext is not HomeViewModel { IsDesktop: true })
        {
            args.Cancel = true;
        }
    }

    private async void OnCopyInvitationClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if ((sender as Control)?.DataContext is GuestKeysViewModel { Invitation: { } invitation } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(invitation);
        }
    }

    private async void OnCopyLinkClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if ((sender as Control)?.DataContext is GuestKeysViewModel { Link: { } link } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(link);
        }
    }

    private async void OnCopyNameClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (NodeOf(sender) is { } node && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(node.Name);
        }
    }

    private async void OnCopyRelativePathClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (NodeOf(sender) is { } node && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(node.Path);
        }
    }

    private async void OnCopyAbsolutePathClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (NodeOf(sender) is { } node && (DataContext as HomeViewModel)?.Active is { } workspace && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(workspace.AbsolutePath(node.Path));
        }
    }

    private void CloseSessions(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        if (DataContext is HomeViewModel home)
        {
            home.Sessions.IsOpen = false;
        }
    }

    private void OnTopBarPointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        if (DataContext is not HomeViewModel { IsDesktop: true } || TopLevel.GetTopLevel(this) is not Window window || !args.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (args.Source is Visual source && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(source, true) is not null)
        {
            return;
        }

        if (args.ClickCount == 2)
        {
            window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        else
        {
            window.BeginMoveDrag(args);
        }
    }

    private async void OnCopyPathClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if ((DataContext as HomeViewModel)?.Active is { } workspace && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(workspace.Workspace.Folder);
        }
    }

    private void OnOpenFolderClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if ((DataContext as HomeViewModel)?.Active is not { } workspace)
        {
            return;
        }

        string folder = workspace.Workspace.Folder;

        if (!Directory.Exists(folder))
        {
            workspace.Files.Fail($"The folder {folder} is on the server, not on this machine.");
            return;
        }

        string command = OperatingSystem.IsWindows() ? "explorer" : OperatingSystem.IsMacOS() ? "open" : "xdg-open";

        try
        {
            using System.Diagnostics.Process? process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(command, $"\"{folder}\"") { UseShellExecute = false });
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            workspace.Files.Fail($"The folder could not be opened: {exception.Message}");
        }
    }

    private async void OnCopyOutputClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if ((DataContext as HomeViewModel)?.Active?.Scripts.Displayed is { } script && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(script.Output);
        }
    }

    private void OnOutputScrolled(object? sender, ScrollChangedEventArgs args)
    {
        if (sender is ScrollViewer { DataContext: ScriptsViewModel { AutoScroll: true } } scroller && args.ExtentDelta.Y > 0)
        {
            scroller.ScrollToEnd();
        }
    }

    private void OnOutputAutoScrollToggled(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is Avalonia.Controls.Primitives.ToggleButton { IsChecked: true })
        {
            this.FindControl<ScrollViewer>("OutputScroller")?.ScrollToEnd();
        }
    }

    private void OnImageZoomOut(object? sender, Avalonia.Interactivity.RoutedEventArgs args) => this.FindControl<ImageView>("ImagePreview")?.ZoomOut();

    private void OnImageZoomIn(object? sender, Avalonia.Interactivity.RoutedEventArgs args) => this.FindControl<ImageView>("ImagePreview")?.ZoomIn();

    private void OnImageActualSize(object? sender, Avalonia.Interactivity.RoutedEventArgs args) => this.FindControl<ImageView>("ImagePreview")?.ToggleActualSize();

    private void OnChatAutoScrollToggled(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is Avalonia.Controls.Primitives.ToggleButton { IsChecked: true } && this.FindControl<ScrollViewer>("MessageScroller") is { } scroller)
        {
            if (scroller.DataContext is ChatViewModel chat)
            {
                chat.IsAtEnd = true;
            }

            scroller.ScrollToEnd();
        }
    }

    private void OnMarkdownScrolled(object? sender, ScrollChangedEventArgs args)
    {
        if (sender is ScrollViewer { Content: MarkdownView view } scroller)
        {
            view.UpdateTrail(scroller.Offset.Y);
        }
    }

    private void OnOutlineChosen(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is Control { Tag: int index })
        {
            this.FindControl<MarkdownView>("MarkdownPreview")?.ScrollTo(index);
            this.FindControl<Button>("MarkdownOutlineButton")?.Flyout?.Hide();
        }
    }

    private void OnTrailChosen(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is Control { Tag: int index })
        {
            this.FindControl<MarkdownView>("MarkdownPreview")?.ScrollTo(index);
        }
    }

    private void OnFoldLevelChosen(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is Control control && int.TryParse($"{control.Tag}", CultureInfo.InvariantCulture, out int level))
        {
            this.FindControl<MarkdownView>("MarkdownPreview")?.FoldToLevel(level);
            this.FindControl<Button>("MarkdownLevelButton")?.Flyout?.Hide();
        }
    }

    private void OnFindToggled(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is Avalonia.Controls.Primitives.ToggleButton { IsChecked: true })
        {
            FocusFind();
        }
    }

    private void OnSearchToggled(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is Avalonia.Controls.Primitives.ToggleButton { IsChecked: true })
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("SearchBox")?.Focus(), Avalonia.Threading.DispatcherPriority.Background);
        }
    }

    private void FocusFind() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (this.FindControl<TextBox>("FindBox") is { } box)
        {
            box.Focus();
            box.SelectAll();
        }
    }, Avalonia.Threading.DispatcherPriority.Background);

    /// <inheritdoc />
    protected override void OnKeyDown(Avalonia.Input.KeyEventArgs args)
    {
        base.OnKeyDown(args);

        if (args.Key == Avalonia.Input.Key.F && args.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) && (DataContext as HomeViewModel)?.Active?.Files is { IsFindable: true } files)
        {
            files.Find.IsOpen = true;
            FocusFind();
            args.Handled = true;
        }
    }

    private async void OnMessagesScrolled(object? sender, ScrollChangedEventArgs args)
    {
        if (sender is not ScrollViewer scroller || scroller.DataContext is not ChatViewModel chat)
        {
            return;
        }

        if (args.ExtentDelta.Y == 0 && args.OffsetDelta.Y != 0)
        {
            CaptureOnScreen(scroller);
        }

        bool bottom = scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 2;

        // Moving to the end leaves it there; moving up takes it away, also in a change that brought a new height with it.
        if (args.OffsetDelta.Y < 0 || args.OffsetDelta.Y > 0 && args.ExtentDelta.Y == 0)
        {
            chat.IsAtEnd = bottom;
        }

        // A chat left at its end stays there while it grows. Anywhere else a height that grows is not new output, which alone moves it: older messages, text that wraps anew and content that is drawn late all grow it.
        if (args.ExtentDelta.Y > 0 && chat.AutoScroll && chat.IsAtEnd)
        {
            scroller.ScrollToEnd();
            return;
        }

        if ((args.OffsetDelta.Y != 0 && args.ExtentDelta.Y == 0) || anchor?.IsAttachedToVisualTree() != true)
        {
            CaptureAnchor(scroller);
        }

        bool scrollable = scroller.Extent.Height > scroller.Viewport.Height + 1;

        if (scrollable && scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 1)
        {
            // A jump back that is reading older messages is not done with them yet, though the end is still on screen.
            if (!jumping)
            {
                chat.TrimToNewest();
            }

            return;
        }

        if (args.ExtentDelta.Y == 0 && args.OffsetDelta.Y < 0 && scroller.Offset.Y <= 1)
        {
            await LoadOlderMessages(chat);
        }
    }

    private async void OnMessagesWheel(object? sender, Avalonia.Input.PointerWheelEventArgs args)
    {
        if (sender is ScrollViewer { DataContext: ChatViewModel chat } scroller && args.Delta.Y > 0 && scroller.Offset.Y <= 1)
        {
            await LoadOlderMessages(chat);
        }
    }

    // One read at a time, which whoever asks while it is under way waits for too.
    private Task<bool> LoadOlderMessages(ChatViewModel chat) => olderRead is { IsCompleted: false } ? olderRead : olderRead = chat.LoadOlder();

    private async void OnPreviousInputClick(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (jumping || this.FindControl<ScrollViewer>("MessageScroller") is not { DataContext: ChatViewModel chat } scroller)
        {
            return;
        }

        jumping = true;

        try
        {
            await JumpToPreviousInput(scroller, chat);
        }
        finally
        {
            jumping = false;
        }
    }

    private async void OnEntryRequested(ActivityEntry entry)
    {
        if (jumping || this.FindControl<ScrollViewer>("MessageScroller") is not { DataContext: ChatViewModel chat } scroller)
        {
            return;
        }

        jumping = true;

        try
        {
            await JumpToEntry(scroller, chat, entry);
        }
        finally
        {
            jumping = false;
        }
    }

    private async Task JumpToEntry(ScrollViewer scroller, ChatViewModel chat, ActivityEntry entry)
    {
        // Auto scroll would take the chat back to its end, also while older messages are read.
        chat.AutoScroll = false;
        chat.IsAtEnd = false;
        returning = null;

        while (chat.IsBehind(entry) && await LoadOlderMessages(chat) && followed == chat)
        {
        }

        // The conversation was hidden until now, so it is laid out before anything in it has a place.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);

        if (followed != chat || this.FindControl<ItemsControl>("MessageList") is not { } list || chat.FindEntry(entry) is not { } message)
        {
            return;
        }

        UpdateLayout();
        Compensate(scroller);
        int index = chat.Messages.IndexOf(message);

        // An input goes to the top as with the jump to the previous one, without the room around it.
        if (list.ContainerFromIndex(index) is { } container && ContentTop(container.GetVisualDescendants().OfType<Border>().FirstOrDefault(border => border.Name == "UserEntry") ?? container, list) is { } top)
        {
            chat.IsAtEnd = false;
            scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, top));
        }
    }

    // When no input that is loaded starts above what is on screen, older messages are read until one does.
    private async Task JumpToPreviousInput(ScrollViewer scroller, ChatViewModel chat)
    {
        bool autoScroll = chat.AutoScroll;
        bool atEnd = chat.IsAtEnd;

        do
        {
            // What was added a moment ago has no place of its own yet, and what was read in front moves the rest down.
            UpdateLayout();
            Compensate(scroller);

            if (PreviousInputTop(scroller, chat) is { } top)
            {
                // Auto scroll would take the chat back to its end with the next output.
                chat.AutoScroll = false;
                chat.IsAtEnd = false;
                returning = null;
                scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, top));
                return;
            }

            // Also while reading: output that arrives meanwhile would take the chat to its end and drop what was read.
            chat.AutoScroll = false;
        }
        while (await LoadOlderMessages(chat) && followed == chat);

        // There is nowhere to go, so the chat is left as it was.
        chat.AutoScroll = autoScroll;

        if (autoScroll && atEnd && followed == chat)
        {
            ScrollMessagesToEnd();
        }
    }

    private double? PreviousInputTop(ScrollViewer scroller, ChatViewModel chat)
    {
        if (this.FindControl<ItemsControl>("MessageList") is not { } list)
        {
            return null;
        }

        for (int index = chat.Messages.Count - 1; index >= 0; index--)
        {
            if (chat.Messages[index].Role == MessageRole.User
                && list.ContainerFromIndex(index)?.GetVisualDescendants().OfType<Border>().FirstOrDefault(border => border.Name == "UserEntry") is { } entry
                && ContentTop(entry, list) is { } top && top < scroller.Offset.Y - 1)
            {
                return top;
            }
        }

        return null;
    }

    private void CaptureAnchor(ScrollViewer scroller)
    {
        anchor = null;

        if (this.FindControl<ItemsControl>("MessageList") is not { ItemsPanelRoot: { } panel } list)
        {
            return;
        }

        foreach (Control child in panel.Children)
        {
            if (ContentTop(child, list) is { } top && top + child.Bounds.Height - scroller.Offset.Y > 0.5)
            {
                anchor = child;
                anchorContent = top;
                anchorIndex = IndexOfMessage(child);
                return;
            }
        }
    }

    private double HowFarAnchorMoved()
    {
        if (anchor is not { } kept || !kept.IsAttachedToVisualTree() || this.FindControl<ItemsControl>("MessageList") is not { } list || ContentTop(kept, list) is not { } top)
        {
            return 0;
        }

        return top - anchorContent;
    }

    private int IndexOfMessage(Control child) => child.DataContext is ChatMessage message && followed is { } chat ? chat.Messages.IndexOf(message) : -1;

    private void Compensate(ScrollViewer scroller)
    {
        double moved = HowFarAnchorMoved();

        if (Math.Abs(moved) < 0.5)
        {
            return;
        }

        anchorContent += moved;
        int index = anchor is { } kept ? IndexOfMessage(kept) : -1;

        bool removed = index >= 0 && index < anchorIndex;

        if (index >= 0)
        {
            anchorIndex = index;
        }

        if (removed)
        {
            return;
        }

        scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, scroller.Offset.Y + moved));
    }

    private double? ContentTop(Control child, ItemsControl list) => child.TranslatePoint(new Avalonia.Point(0, 0), list) is { } at ? at.Y + list.Margin.Top : null;

    private void OnMessagesLaidOut(object? sender, EventArgs args)
    {
        if (sender is not ScrollViewer scroller || followed is null)
        {
            return;
        }

        if (returning is not null && Return(scroller))
        {
            return;
        }

        if (anchor?.IsAttachedToVisualTree() != true)
        {
            CaptureAnchor(scroller);
            return;
        }

        Compensate(scroller);
        CaptureOnScreen(scroller);
    }

    private void OnMessagesReplaced(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
    {
        if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset && followed is { } chat && !(chat.AutoScroll && chat.IsAtEnd) && onScreen.Count > 0)
        {
            returning = [.. onScreen];
            returnAttempts = 0;
        }
    }

    private void CaptureOnScreen(ScrollViewer scroller)
    {
        onScreen.Clear();

        if (this.FindControl<ItemsControl>("MessageList") is not { ItemsPanelRoot: { } panel } list)
        {
            return;
        }

        foreach (Control child in panel.Children)
        {
            if (child.DataContext is ChatMessage message && ContentTop(child, list) is { } top && top + child.Bounds.Height - scroller.Offset.Y > 0.5 && top - scroller.Offset.Y < scroller.Viewport.Height)
            {
                onScreen.Add((message, top - scroller.Offset.Y));

                if (onScreen.Count >= 40)
                {
                    return;
                }
            }
        }
    }

    private bool Return(ScrollViewer scroller)
    {
        if (returning is not { } wanted || this.FindControl<ItemsControl>("MessageList") is not { ItemsPanelRoot: { } panel } list)
        {
            returning = null;
            return false;
        }

        foreach ((ChatMessage message, double top) in wanted)
        {
            foreach (Control child in panel.Children)
            {
                if (child.DataContext is ChatMessage shown && shown.Role == message.Role && shown.IsCommit == message.IsCommit && shown.IsNotice == message.IsNotice && shown.IsResponse == message.IsResponse && shown.Text == message.Text && (shown.Time is null || message.Time is null || shown.Time == message.Time) && ContentTop(child, list) is { } content)
                {
                    returning = null;
                    scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, content - top));
                    anchor = child;
                    anchorContent = content;
                    anchorIndex = IndexOfMessage(child);
                    return true;
                }
            }
        }

        if (++returnAttempts > 5)
        {
            returning = null;
        }

        return false;
    }

    private void OnMessagesChanged(object? sender, EventArgs args)
    {
        olderRead = null;
        anchor = null;

        if (sender is not ScrollViewer scroller)
        {
            return;
        }

        if (!laidOutHooked)
        {
            laidOutHooked = true;
            scroller.LayoutUpdated += OnMessagesLaidOut;
        }

        if (followed is not null)
        {
            followed.Loaded -= ScrollMessagesToEnd;
            followed.OutputArrived -= FollowOutput;
            followed.EntryRequested -= OnEntryRequested;
            followed.Messages.CollectionChanged -= OnMessagesReplaced;
        }

        onScreen.Clear();
        returning = null;
        followed = scroller.DataContext as ChatViewModel;

        if (followed is not null)
        {
            followed.Loaded += ScrollMessagesToEnd;
            followed.OutputArrived += FollowOutput;
            followed.EntryRequested += OnEntryRequested;
            followed.Messages.CollectionChanged += OnMessagesReplaced;
        }

        ScrollMessagesToEnd();
    }

    private void FollowOutput()
    {
        if (followed is { AutoScroll: true })
        {
            // What was on screen is not returned to, and the layouts the output still needs keep the end in view.
            returning = null;
            ScrollMessagesToEnd();
        }
    }

    private void ScrollMessagesToEnd()
    {
        if (this.FindControl<ScrollViewer>("MessageScroller") is { } scroller)
        {
            if (followed is not null)
            {
                followed.IsAtEnd = true;
            }

            Avalonia.Threading.Dispatcher.UIThread.Post(scroller.ScrollToEnd, Avalonia.Threading.DispatcherPriority.Background);
        }
    }

    private void CloseCombinePrompts(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        if (DataContext is HomeViewModel { Active: { } active })
        {
            active.PromptCombiner.IsOpen = false;
        }
    }

    private void ClosePromptEditor(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        if (DataContext is HomeViewModel { Active: { } active })
        {
            active.PromptEditor.IsOpen = false;
        }
    }

    private void CloseSendOptions(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        if (DataContext is HomeViewModel { Active: { } active })
        {
            active.SendOptions.IsOpen = false;
        }
    }

    private void CloseUsage(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        if (DataContext is HomeViewModel model)
        {
            model.IsUsageOpen = false;
        }
    }

    private void CloseDrawer(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        if (DataContext is HomeViewModel model)
        {
            model.IsDrawerOpen = false;
        }
    }
}
