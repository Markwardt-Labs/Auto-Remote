namespace Markwardt.AutoRemote.Tests;

/// <summary>
/// A mocked prompter host over a fake prompter whose sessions it makes the way the real host does, without the environment and the files; moving a session does nothing.
/// </summary>
internal sealed class HostMock
{
    /// <summary>
    /// Initializes a new instance of the <see cref="HostMock" /> class.
    /// </summary>
    /// <param name="prompter">The fake prompter every session is made by.</param>
    public HostMock(FakePrompter prompter)
    {
        Prompter = prompter;
        Mock.Setup(x => x.Prompter).Returns(prompter);
        Mock.Setup(x => x.Get()).Returns(new AiEnvironment());
        Mock.Setup(x => x.Setup(It.IsAny<AiService>(), It.IsAny<string?>())).Returns((AiService service, string? key) => Setup(service, key));
        Mock.Setup(x => x.CreateSession(It.IsAny<string>(), It.IsAny<AiService>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(async (string folder, AiService service, string? key, CancellationToken cancellation) =>
        {
            await using IPromptSession session = await prompter.Create(Setup(service, key) with { WorkspacePath = folder }, cancellation: cancellation);
            return session.Id;
        });
        Mock.Setup(x => x.OpenSession(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<AiService>(), It.IsAny<PromptSessionOptions>(), It.IsAny<CancellationToken>())).Returns(async (string? id, string folder, AiService service, PromptSessionOptions options, CancellationToken cancellation) =>
        {
            try
            {
                return await prompter.LoadOrCreate(id, Setup(service, null) with { WorkspacePath = folder }, options, cancellation);
            }
            catch (PromptException exception)
            {
                throw exception.Reported();
            }
        });
        Mock.Setup(x => x.For(It.IsAny<string>())).Returns(prompter);
        Mock.Setup(x => x.Instructions(It.IsAny<string?>())).Returns((string? note) => BuiltIn.Compose(note));
        Mock.Setup(x => x.UserInstructions(It.IsAny<string?>())).Returns((string? stored) => BuiltIn.Visible(stored));
        Mock.Setup(x => x.Adopt(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        Mock.Setup(x => x.MoveSession(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    /// <summary>
    /// Gets the built-in instructions the mocked host gives, as the real one does.
    /// </summary>
    public BuiltInInstructions BuiltIn { get; } = new();

    /// <summary>
    /// Gets the mock, to set up and verify.
    /// </summary>
    public Mock<IPrompterHost> Mock { get; } = new();

    /// <summary>
    /// Gets the fake prompter.
    /// </summary>
    public FakePrompter Prompter { get; }

    /// <summary>
    /// Gets the host to give to what is tested.
    /// </summary>
    public IPrompterHost Object => Mock.Object;

    private PromptSetup Setup(AiService service, string? key)
        => service switch
        {
            AiService.Codex => new CodexSetup { ApiKey = key },
            AiService.Local => new LocalSetup { Model = "medium" },
            _ => new ClaudeSetup { ApiKey = key }
        };
}
