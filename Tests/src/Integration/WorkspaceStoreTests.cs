namespace Markwardt.AutoRemote.Tests.Integration;

public sealed class WorkspaceStoreTests
{
    [Fact]
    public async Task SaveThenLoad_RoundTripsWorkspacesAndGroups()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("data/workspaces.json"));
        WorkspaceGroup group = new() { Id = Guid.NewGuid(), Name = "Work" };
        StoredWorkspace workspace = new() { Id = Guid.NewGuid(), GroupId = group.Id, SessionId = Guid.NewGuid().ToString("N") };

        await store.Save(new StoredCatalog { Groups = [group], Workspaces = [workspace] }, CancellationToken.None);

        WorkspaceStore reopened = new();
        reopened.Open(temp.Combine("data/workspaces.json"));
        StoredCatalog loaded = await reopened.Load(CancellationToken.None);

        Assert.Equal([workspace], loaded.Workspaces);
        Assert.Equal([group], loaded.Groups);
    }

    [Fact]
    public async Task Load_WithoutFileIsEmpty()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));

        StoredCatalog loaded = await store.Load(CancellationToken.None);

        Assert.Empty(loaded.Workspaces);
        Assert.Empty(loaded.Groups);
    }

    [Fact]
    public async Task Load_InvalidFileThrowsInvalidData()
    {
        using TempFolder temp = new();
        File.WriteAllText(temp.Combine("workspaces.json"), "{ nope");
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));

        await Assert.ThrowsAsync<InvalidDataException>(() => store.Load(CancellationToken.None));
    }

    [Fact]
    public async Task Save_StoresOnlyWhoTheWorkspaceIsItsSessionAndItsGroup()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        WorkspaceStore store = new();
        store.Open(path);
        string session = Guid.NewGuid().ToString("N");

        await store.Save(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = Guid.NewGuid(), SessionId = session }] }, CancellationToken.None);

        JsonObject workspace = JsonNode.Parse(await File.ReadAllTextAsync(path))!["workspaces"]![0]!.AsObject();
        Assert.Equal(["id", "sessionId", "groupId", "isTracked"], workspace.Select(pair => pair.Key));
        Assert.Equal(session, workspace["sessionId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Save_KeepsTheAdoptMarkOfAWorkspaceWhoseSessionStillNeedsItAndLeavesItOutOtherwise()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        WorkspaceStore store = new();
        store.Open(path);
        string session = Guid.NewGuid().ToString("N");

        await store.Save(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = Guid.NewGuid(), SessionId = session, Adopt = true }, new StoredWorkspace { Id = Guid.NewGuid(), SessionId = session }] }, CancellationToken.None);
        StoredCatalog loaded = await store.Load(CancellationToken.None);

        JsonArray workspaces = JsonNode.Parse(await File.ReadAllTextAsync(path))!["workspaces"]!.AsArray();
        Assert.Equal((true, false), (workspaces[0]!.AsObject().ContainsKey("adopt"), workspaces[1]!.AsObject().ContainsKey("adopt")));
        Assert.Equal((true, false), (loaded.Workspaces[0].Adopt, loaded.Workspaces[1].Adopt));
    }

    [Fact]
    public async Task Save_KeepsTheFolderAndProviderOfAWorkspaceThatHasNoSessionYet()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        WorkspaceStore store = new();
        store.Open(path);

        await store.Save(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = Guid.NewGuid(), Folder = "/work/old", Service = AiService.Codex }] }, CancellationToken.None);
        StoredWorkspace loaded = (await store.Load(CancellationToken.None)).Workspaces.Single();

        Assert.Equal((null, "/work/old", AiService.Codex), (loaded.SessionId, loaded.Folder, loaded.Service));
    }

    [Fact]
    public async Task SaveAttachmentThenDeleteAttachments_KeepsTheFileUntilTheWorkspaceIsDeleted()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();

        string path = await store.SaveAttachment(id, "../pic.png", new byte[] { 1, 2 }, CancellationToken.None);

        Assert.True(File.Exists(path));
        Assert.EndsWith("-pic.png", path);
        store.DeleteAttachments(id);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Messages_AreAppendedInOrderReplacedWholeAndDeletedWithTheWorkspace()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        DateTimeOffset time = DateTimeOffset.UtcNow;

        Assert.Null(await store.LoadMessages(id, CancellationToken.None));

        await store.AppendMessage(id, new ChatMessage { Role = MessageRole.User, Text = "multi\nline \"quoted\"", Time = time }, CancellationToken.None);
        await store.AppendMessage(id, new ChatMessage { Role = MessageRole.Assistant, Text = "answer" }, CancellationToken.None);

        WorkspaceStore reopened = new();
        reopened.Open(temp.Combine("workspaces.json"));
        IReadOnlyList<ChatMessage> loaded = (await reopened.LoadMessages(id, CancellationToken.None))!;
        Assert.Equal([("multi\nline \"quoted\"", MessageRole.User, (DateTimeOffset?)time), ("answer", MessageRole.Assistant, null)], loaded.Select(message => (message.Text, message.Role, message.Time)).ToList());

        await store.SaveMessages(id, [new ChatMessage { Role = MessageRole.User, Text = "only" }], CancellationToken.None);
        Assert.Equal(["only"], (await store.LoadMessages(id, CancellationToken.None))!.Select(message => message.Text).ToList());

        store.DeleteMessages(id);
        Assert.Null(await store.LoadMessages(id, CancellationToken.None));
    }

    [Fact]
    public async Task LoadMessages_KeepsUpWithWhatIsWrittenAfterAChatWasRead()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        // More chats than are kept parsed, so some are read from their files again.
        Guid[] ids = [.. Enumerable.Range(0, 12).Select(_ => Guid.NewGuid())];

        foreach (Guid id in ids)
        {
            await store.AppendMessage(id, new ChatMessage { Role = MessageRole.User, Text = "first" }, CancellationToken.None);
            Assert.Single((await store.LoadMessages(id, CancellationToken.None))!);
        }

        foreach (Guid id in ids)
        {
            IReadOnlyList<ChatMessage> before = (await store.LoadMessages(id, CancellationToken.None))!;
            await store.AppendMessage(id, new ChatMessage { Role = MessageRole.Assistant, Text = "second" }, CancellationToken.None);

            Assert.Single(before);
            Assert.Equal(["first", "second"], (await store.LoadMessages(id, CancellationToken.None))!.Select(message => message.Text));
        }

        // A file changed by something else is read again.
        await File.AppendAllTextAsync(temp.Combine($"chats/{ids[^1]:N}.jsonl"), "{\"role\":\"User\",\"text\":\"by hand\"}\n");
        Assert.Equal(3, (await store.LoadMessages(ids[^1], CancellationToken.None))!.Count);
    }

    [Fact]
    public async Task PurgeMessages_RemovesWhatIsOlderAndLeavesAnEmptiedChatInPlace()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        Guid mixed = Guid.NewGuid();
        Guid old = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await store.PurgeMessages(now, CancellationToken.None);
        await store.SaveMessages(mixed, [new ChatMessage { Role = MessageRole.User, Text = "old", Time = now.AddDays(-40) }, new ChatMessage { Role = MessageRole.User, Text = "new", Time = now }], CancellationToken.None);
        await store.SaveMessages(old, [new ChatMessage { Role = MessageRole.User, Text = "old", Time = now.AddDays(-40) }], CancellationToken.None);

        await store.PurgeMessages(now.AddDays(-30), CancellationToken.None);

        Assert.Equal("new", Assert.Single((await store.LoadMessages(mixed, CancellationToken.None))!).Text);
        Assert.Empty((await store.LoadMessages(old, CancellationToken.None))!);
    }

    [Fact]
    public async Task AppendMessage_DropsTheOldestOnceTheChatIsPastItsSize()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new(1000, 1000);
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();

        for (int number = 1; number <= 30; number++)
        {
            await store.AppendMessage(id, new ChatMessage { Role = MessageRole.User, Text = $"m{number} {new string('x', 90)}" }, CancellationToken.None);
        }

        Assert.True(new FileInfo(temp.Combine($"chats/{id:N}.jsonl")).Length <= 1200);
        Assert.StartsWith("m30 ", (await store.LoadMessages(id, CancellationToken.None))![^1].Text);
    }

    [Fact]
    public async Task AppendMessage_PurgesTheOldestMessagesOnceTheChatGrowsPastItsLimit()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new(10);
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();

        for (int number = 1; number <= 12; number++)
        {
            await store.AppendMessage(id, new ChatMessage { Role = MessageRole.User, Text = $"m{number}" }, CancellationToken.None);
        }

        Assert.Equal(12, (await store.LoadMessages(id, CancellationToken.None))!.Count);

        await store.AppendMessage(id, new ChatMessage { Role = MessageRole.User, Text = "m13" }, CancellationToken.None);

        Assert.Equal(Enumerable.Range(4, 10).Select(number => $"m{number}").ToList(), (await store.LoadMessages(id, CancellationToken.None))!.Select(message => message.Text).ToList());
    }

    [Fact]
    public async Task AppendMessage_PurgesAnAlreadyOversizedChatAfterARestartOfTheServer()
    {
        using TempFolder temp = new();
        WorkspaceStore big = new(1000);
        big.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        await big.SaveMessages(id, [.. Enumerable.Range(1, 30).Select(number => new ChatMessage { Role = MessageRole.User, Text = $"m{number}" })], CancellationToken.None);
        WorkspaceStore small = new(10);
        small.Open(temp.Combine("workspaces.json"));

        await small.AppendMessage(id, new ChatMessage { Role = MessageRole.Assistant, Text = "m31" }, CancellationToken.None);

        Assert.Equal(Enumerable.Range(22, 10).Select(number => $"m{number}").ToList(), (await small.LoadMessages(id, CancellationToken.None))!.Select(message => message.Text).ToList());
    }

    [Fact]
    public async Task SaveMessages_KeepsOnlyTheNewestMessagesThatFitTheLimits()
    {
        using TempFolder temp = new();
        WorkspaceStore counted = new(5);
        counted.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        List<ChatMessage> all = [.. Enumerable.Range(1, 8).Select(number => new ChatMessage { Role = MessageRole.User, Text = $"m{number}" })];

        await counted.SaveMessages(id, all, CancellationToken.None);

        Assert.Equal(["m4", "m5", "m6", "m7", "m8"], (await counted.LoadMessages(id, CancellationToken.None))!.Select(message => message.Text).ToList());

        WorkspaceStore sized = new(100, 150);
        sized.Open(temp.Combine("workspaces.json"));
        await sized.SaveMessages(id, all, CancellationToken.None);

        IReadOnlyList<ChatMessage> kept = (await sized.LoadMessages(id, CancellationToken.None))!;
        Assert.InRange(kept.Count, 1, 7);
        Assert.Equal("m8", kept[^1].Text);
        Assert.True(new FileInfo(temp.Combine($"chats/{id:N}.jsonl")).Length <= 150);

        await sized.SaveMessages(id, [new ChatMessage { Role = MessageRole.Assistant, Text = new string('x', 500) }], CancellationToken.None);
        Assert.Single((await sized.LoadMessages(id, CancellationToken.None))!);
    }

    [Fact]
    public async Task LoadMessages_SkipsALineThatIsNotAMessage()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        await store.AppendMessage(id, new ChatMessage { Role = MessageRole.User, Text = "kept" }, CancellationToken.None);
        File.AppendAllText(temp.Combine($"chats/{id:N}.jsonl"), "{broken\n");
        await store.AppendMessage(id, new ChatMessage { Role = MessageRole.Assistant, Text = "also kept" }, CancellationToken.None);

        Assert.Equal(["kept", "also kept"], (await store.LoadMessages(id, CancellationToken.None))!.Select(message => message.Text).ToList());
    }

    [Fact]
    public async Task Load_UpgradesAFileAnEarlierReleaseWroteAndKeepsTheOriginal()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        Guid group = Guid.NewGuid();
        string current = Guid.NewGuid().ToString("N");
        string legacy = Guid.NewGuid().ToString();
        string original = $$"""
            { "groups": [ { "id": "{{group}}", "name": "Work" } ], "workspaces": [
              { "id": "{{Guid.NewGuid()}}", "folder": "/work/app", "service": "OpenCode", "model": "Haiku", "effort": "XHigh", "aiSessionId": "{{current}}", "groupId": "{{group}}" },
              { "id": "{{Guid.NewGuid()}}", "folder": "/work/two", "service": "OpenCode", "model": "Luna", "aiSessionId": "{{legacy}}" },
              { "id": "{{Guid.NewGuid()}}", "folder": "/work/three" } ] }
            """;
        await File.WriteAllTextAsync(path, original);
        WorkspaceStore store = new();
        store.Open(path);

        StoredCatalog loaded = await store.Load(CancellationToken.None);

        StoredWorkspace first = loaded.Workspaces[0];
        Assert.Equal((current, group, null, null, true), (first.SessionId, first.GroupId, first.Folder, first.Service, first.Adopt));
        Assert.False(loaded.Workspaces[1].Adopt || loaded.Workspaces[2].Adopt);
        Assert.Equal((null, "/work/two", AiService.Local), (loaded.Workspaces[1].SessionId, loaded.Workspaces[1].Folder, loaded.Workspaces[1].Service));
        Assert.Equal((null, "/work/three"), (loaded.Workspaces[2].SessionId, loaded.Workspaces[2].Folder));
        JsonObject stored = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        Assert.Equal(6, stored["version"]!.GetValue<int>());
        Assert.All(stored["workspaces"]!.AsArray(), workspace => Assert.True(workspace!["model"] is null && workspace["effort"] is null && workspace["aiSessionId"] is null));
        Assert.Equal(original, await File.ReadAllTextAsync(path + ".v1.bak"));
    }

    [Fact]
    public async Task Load_UpgradesAFileOfTheLastReleaseThatKeptFoldersAndServicesBySessionToJustTheSession()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        string session = Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(path, $$"""{ "version": 2, "groups": [], "workspaces": [ { "id": "{{Guid.NewGuid()}}", "folder": "/work/app", "service": "Codex", "aiSessionId": "{{session}}" } ] }""");
        WorkspaceStore store = new();
        store.Open(path);

        StoredWorkspace loaded = (await store.Load(CancellationToken.None)).Workspaces.Single();

        Assert.Equal((session, null, null, true), (loaded.SessionId, loaded.Folder, loaded.Service, loaded.Adopt));
        Assert.True(File.Exists(path + ".v2.bak"));
        Assert.False(File.Exists(path + ".v1.bak"));
    }

    [Fact]
    public async Task Load_TurnsTheReviewAndExpandPromptsOfAWorkspaceIntoPromptsOfItsOwnInPlaceOfTheGlobalOnes()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        string original = $$"""
            { "version": 3, "groups": [], "workspaces": [
              { "id": "{{Guid.NewGuid()}}", "sessionId": "{{Guid.NewGuid():N}}", "reviewPrompt": "my review", "expandPrompt": " my expand ", "statusMinutes": 3 },
              { "id": "{{Guid.NewGuid()}}", "sessionId": "{{Guid.NewGuid():N}}", "expandPrompt": "only expand" },
              { "id": "{{Guid.NewGuid()}}", "sessionId": "{{Guid.NewGuid():N}}", "reviewPrompt": " " } ] }
            """;
        await File.WriteAllTextAsync(path, original);
        WorkspaceStore store = new();
        store.Open(path);

        StoredCatalog loaded = await store.Load(CancellationToken.None);

        Assert.Equal(["Review:my review", "Expand:my expand"], loaded.Workspaces[0].SavedPrompts!.Select(prompt => $"{prompt.Name}:{prompt.Prompt}"));
        Assert.Equal([SavedPrompt.DefaultReview.Id, SavedPrompt.DefaultExpand.Id], loaded.Workspaces[0].DisabledPrompts!);
        // An identifier of their own, since the global ones go on under theirs.
        Assert.Equal(4, loaded.Workspaces[0].SavedPrompts!.Select(prompt => prompt.Id).Concat(loaded.Workspaces[0].DisabledPrompts!).Distinct().Count());
        Assert.Equal(3, loaded.Workspaces[0].StatusMinutes);
        Assert.Equal(["Expand:only expand"], loaded.Workspaces[1].SavedPrompts!.Select(prompt => $"{prompt.Name}:{prompt.Prompt}"));
        Assert.Equal([SavedPrompt.DefaultExpand.Id], loaded.Workspaces[1].DisabledPrompts!);
        Assert.Equal((null, null), (loaded.Workspaces[2].SavedPrompts, loaded.Workspaces[2].DisabledPrompts));
        Assert.DoesNotContain("reviewPrompt", await File.ReadAllTextAsync(path));
        Assert.Equal(original, await File.ReadAllTextAsync(path + ".v3.bak"));
    }

    [Fact]
    public async Task Load_TurnsTheTrackingModesIntoTrackedOrNot()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        string original = $$"""
            { "version": 4, "groups": [], "workspaces": [
              { "id": "{{Guid.NewGuid()}}", "sessionId": "{{Guid.NewGuid():N}}", "tracking": "Simple" },
              { "id": "{{Guid.NewGuid()}}", "sessionId": "{{Guid.NewGuid():N}}", "tracking": "None" },
              { "id": "{{Guid.NewGuid()}}", "sessionId": "{{Guid.NewGuid():N}}", "tracking": "Full" },
              { "id": "{{Guid.NewGuid()}}", "sessionId": "{{Guid.NewGuid():N}}" } ] }
            """;
        await File.WriteAllTextAsync(path, original);
        WorkspaceStore store = new();
        store.Open(path);

        StoredCatalog loaded = await store.Load(CancellationToken.None);

        Assert.Equal([true, false, true, true], loaded.Workspaces.Select(workspace => workspace.IsTracked));
        Assert.DoesNotContain("\"tracking\"", await File.ReadAllTextAsync(path));
        Assert.Equal(original, await File.ReadAllTextAsync(path + ".v4.bak"));
    }

    [Fact]
    public async Task Load_TurnsTheChangesOfAManagedWorkspaceIntoOrdinarySideSessions()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        Guid main = Guid.NewGuid();
        string Change(string name, string fields, string state = "Ready") => $$"""
            {
              "id": "{{Guid.NewGuid()}}", "sessionId": "{{Guid.NewGuid():N}}", "tracking": "Managed",
              "credit": { "contributors": [ { "guest": { "name": "Ada", "email": "ada@example.com", "account": "{{Guid.NewGuid()}}" } } ], "pending": [], "asked": [ {} ], "asker": {}, "settled": false, "queued": {}, "loop": [] },
              "side": {
                "parentId": "{{main}}", "name": "{{name}}", "service": "ClaudeCode", "state": "{{state}}", "startedFrom": "Commit", "root": "/data/sessions", "folder": "/data/sessions/{{name}}",
                "startCommit": "{{new string('a', 40)}}", "baseTree": "{{new string('b', 40)}}", "integrateWhenFinished": false, "markedComplete": true, "commitBringIn": true, "isSpeculation": false, "question": null,
                {{fields}}
              }
            }
            """;
        string flags = "\"autoComplete\": true, \"autoCompleteByOwner\": true, \"completionDue\": true, \"autoMerge\": true";
        string original = $$"""
            { "version": 5, "groups": [], "workspaces": [
              {
                "id": "{{main}}", "sessionId": "{{Guid.NewGuid():N}}", "linkName": "app", "tracking": "Managed", "autoMerge": "All", "commitName": "Boss", "commitEmail": "boss@example.com",
                "cycles": [ { "cycle": { "id": "{{Guid.NewGuid()}}", "settings": { "repeat": { "prompt": "tidy up", "intervalSeconds": 60, "condition": "Forever" }, "autoComplete": true }, "created": 3, "isPaused": false }, "author": { "guest": null }, "byOwner": true, "title": "Tidy up" } ]
              },
              {{Change("change-0000001", $"\"title\": \"Add a login page\", \"isComplete\": false, \"isMerging\": false, \"isClosed\": false, \"error\": null, \"unsentTask\": null, \"cycleId\": \"{Guid.NewGuid()}\", {flags}")}},
              {{Change("change-0000002", $"\"title\": \"add a login page\", \"isComplete\": true, \"isMerging\": true, \"isClosed\": false, \"error\": \"It could not be merged.\", \"unsentTask\": null, \"mergeTarget\": \"main\", {flags}")}},
              {{Change("change-0000003", $"\"title\": \"{new string('x', 59)}\\ud83d\\ude00 and more\", \"isComplete\": true, \"isMerging\": false, \"isClosed\": true, \"error\": null, \"unsentTask\": null, {flags}")}},
              {{Change("change-0000004", $"\"title\": \" Main \", \"isComplete\": false, \"isMerging\": false, \"isClosed\": false, \"error\": \"The first task was not sent.\", \"unsentTask\": \"do it\", {flags}")}},
              {{Change("fix-login", $"\"title\": null, \"isComplete\": false, \"isMerging\": false, \"isClosed\": false, \"error\": \"Needs attention\", \"unsentTask\": null, \"integration\": {{ \"senders\": [ {{}} ], \"id\": \"0123456789ab\", \"deliveries\": 1, \"inWork\": true }}, {flags}", "Integrating")}} ] }
            """;
        await File.WriteAllTextAsync(path, original);
        WorkspaceStore store = new();
        store.Open(path);

        StoredCatalog loaded = await store.Load(CancellationToken.None);

        Assert.All(loaded.Workspaces, workspace => Assert.True(workspace.IsTracked));
        Assert.Equal(("app", "Boss", "boss@example.com"), (loaded.Workspaces[0].LinkName, loaded.Workspaces[0].CommitName, loaded.Workspaces[0].CommitEmail));
        StoredSideSession[] sides = [.. loaded.Workspaces.Skip(1).Select(workspace => workspace.Side!)];
        // A name as long as one may be is not cut within a character.
        Assert.Equal(["Add a login page", "add a login page (2)", new string('x', 59), "change-0000004", "fix-login"], sides.Select(side => side.Name));
        Assert.Equal([null, null, null, "The first task was not sent.", "Needs attention"], sides.Select(side => side.Error));
        Assert.Equal([SideSessionState.Ready, SideSessionState.Ready, SideSessionState.Ready, SideSessionState.Ready, SideSessionState.Integrating], sides.Select(side => side.State));
        Assert.All(sides, side => Assert.Equal((main, new string('a', 40), new string('b', 40), SideSessionStart.Commit), (side.ParentId, side.StartCommit, side.BaseTree, side.StartedFrom)));
        Assert.Equal(("0123456789ab", 1, true), (sides[4].Integration!.Id, sides[4].Integration!.Deliveries, sides[4].Integration!.InWork));
        string stored = await File.ReadAllTextAsync(path);
        Assert.All(["tracking", "credit", "cycles", "autoMerge", "title", "isComplete", "isMerging", "isClosed", "autoComplete", "autoCompleteByOwner", "completionDue", "cycleId", "mergeTarget", "senders"], name => Assert.DoesNotContain($"\"{name}\"", stored));
        Assert.Equal(original, await File.ReadAllTextAsync(path + ".v5.bak"));
    }

    [Fact]
    public async Task Save_StoresTheVersionAndTheFileReadsBackAsIs()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        WorkspaceStore store = new();
        store.Open(path);

        await store.Save(new StoredCatalog { Workspaces = [new StoredWorkspace { Id = Guid.NewGuid(), SessionId = Guid.NewGuid().ToString("N") }] }, CancellationToken.None);
        StoredCatalog loaded = await store.Load(CancellationToken.None);

        Assert.Equal(6, JsonNode.Parse(await File.ReadAllTextAsync(path))!["version"]!.GetValue<int>());
        Assert.Single(loaded.Workspaces);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.bak"));
    }

    [Fact]
    public async Task Load_RefusesAFileANewerReleaseWrote()
    {
        using TempFolder temp = new();
        string path = temp.Combine("workspaces.json");
        await File.WriteAllTextAsync(path, """{ "version": 9, "groups": [], "workspaces": [] }""");
        WorkspaceStore store = new();
        store.Open(path);

        await Assert.ThrowsAsync<NewerFileException>(() => store.Load(CancellationToken.None));
    }

    [Fact]
    public async Task Inputs_AreSavedPerWorkspaceReadBackAndDeletedWithIt()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        SavedInput first = new() { Id = Guid.NewGuid(), Text = "multi\nline \"quoted\" 日本語", Time = DateTimeOffset.UtcNow };

        Assert.Empty(await store.LoadInputs(id, CancellationToken.None));

        await store.SaveInputs(id, [first], CancellationToken.None);

        WorkspaceStore reopened = new();
        reopened.Open(temp.Combine("workspaces.json"));
        Assert.Equal([first], await reopened.LoadInputs(id, CancellationToken.None));
        Assert.Empty(await reopened.LoadInputs(Guid.NewGuid(), CancellationToken.None));

        await store.SaveInputs(id, [], CancellationToken.None);
        Assert.False(File.Exists(temp.Combine($"inputs/{id:N}.json")));

        await store.SaveInputs(id, [first], CancellationToken.None);
        store.DeleteInputs(id);
        Assert.Empty(await store.LoadInputs(id, CancellationToken.None));
    }

    [Fact]
    public async Task LoadInputs_IsEmptyForAFileThatCannotBeRead()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        Directory.CreateDirectory(temp.Combine("inputs"));
        File.WriteAllText(temp.Combine($"inputs/{id:N}.json"), "{broken");

        Assert.Empty(await store.LoadInputs(id, CancellationToken.None));
    }

    [Fact]
    public async Task Errors_AreSavedPerWorkspaceReadBackAndDeletedWithIt()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        ErrorEntry first = new() { Time = new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.Zero), Message = "multi\nline \"quoted\" 日本語" };

        Assert.Empty(await store.LoadErrors(id, CancellationToken.None));

        await store.SaveErrors(id, [first], CancellationToken.None);

        WorkspaceStore reopened = new();
        reopened.Open(temp.Combine("workspaces.json"));
        Assert.Equal([first], await reopened.LoadErrors(id, CancellationToken.None));
        Assert.Empty(await reopened.LoadErrors(Guid.NewGuid(), CancellationToken.None));

        await store.SaveErrors(id, [], CancellationToken.None);
        Assert.False(File.Exists(temp.Combine($"errors/{id:N}.json")));

        await store.SaveErrors(id, [first], CancellationToken.None);
        store.DeleteErrors(id);
        Assert.Empty(await store.LoadErrors(id, CancellationToken.None));
    }

    [Fact]
    public async Task LoadErrors_IsEmptyForAFileThatCannotBeRead()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        Directory.CreateDirectory(temp.Combine("errors"));
        File.WriteAllText(temp.Combine($"errors/{id:N}.json"), "{broken");

        Assert.Empty(await store.LoadErrors(id, CancellationToken.None));
    }

    [Fact]
    public async Task Chat_PurgesTheOldestWorkMessagesBeforeAnythingTheUserOrTheAiSaid()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new(maxMessages: 5);
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        foreach (ChatMessage message in new[]
        {
            new ChatMessage { Role = MessageRole.User, Text = "first", Time = now },
            new ChatMessage { Role = MessageRole.Assistant, Text = "work 1", Time = now, IsWork = true },
            new ChatMessage { Role = MessageRole.Assistant, Text = "work 2", Time = now, IsWork = true },
            new ChatMessage { Role = MessageRole.Assistant, Text = "answer", Time = now },
            new ChatMessage { Role = MessageRole.Assistant, Text = "work 3", Time = now, IsWork = true },
            new ChatMessage { Role = MessageRole.User, Text = "second", Time = now },
            new ChatMessage { Role = MessageRole.Assistant, Text = "work 4", Time = now, IsWork = true },
            new ChatMessage { Role = MessageRole.Assistant, Text = "work 5", Time = now, IsWork = true },
        })
        {
            await store.AppendMessage(id, message, CancellationToken.None);
        }

        IReadOnlyList<ChatMessage> kept = (await store.LoadMessages(id, CancellationToken.None))!;

        Assert.Equal(["first", "answer", "work 3", "second", "work 4", "work 5"], kept.Select(message => message.Text));
        Assert.DoesNotContain(kept, message => message.Text is "work 1" or "work 2");
    }

    [Fact]
    public async Task Chat_KeepsTheWorkFlagAndLeavesItOutOfOrdinaryMessages()
    {
        using TempFolder temp = new();
        WorkspaceStore store = new();
        store.Open(temp.Combine("workspaces.json"));
        Guid id = Guid.NewGuid();
        await store.AppendMessage(id, new ChatMessage { Role = MessageRole.Assistant, Text = "said", Time = DateTimeOffset.UtcNow }, CancellationToken.None);
        await store.AppendMessage(id, new ChatMessage { Role = MessageRole.Assistant, Text = "did", Time = DateTimeOffset.UtcNow, IsWork = true }, CancellationToken.None);

        string[] lines = File.ReadAllLines(temp.Combine($"chats/{id:N}.jsonl"));
        IReadOnlyList<ChatMessage> loaded = (await store.LoadMessages(id, CancellationToken.None))!;

        Assert.DoesNotContain("isWork", lines[0]);
        Assert.Contains("\"isWork\":true", lines[1]);
        Assert.Equal([false, true], loaded.Select(message => message.IsWork));
    }
}
