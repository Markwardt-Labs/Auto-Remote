namespace Markwardt.AutoRemote.Client;

/// <summary>
/// The pickers of a model, its version and its effort, which follow the models a provider offers: the version only shows for a model that has several, the effort only for one that has levels, another model starts at its latest version and keeps the effort, or takes the next one down where it does not offer it.
/// </summary>
/// <param name="hasDefault">Whether the model and the effort can be left to the workspace's settings, as they can for one message.</param>
internal sealed class RunPickerViewModel(bool hasDefault) : ViewModelBase
{
    private readonly string leave = "Default";

    private RunChoice choice = RunChoice.Default;

    private ModelCatalog? catalog;

    private IReadOnlyList<Choice<string?>> models = hasDefault ? [new(null, "Default")] : [];

    private IReadOnlyList<Choice<string?>> versions = [];

    private IReadOnlyList<Choice<string?>> efforts = hasDefault ? [new(null, "Default")] : [];

    /// <summary>
    /// Raised when the user picked something.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Gets what is picked.
    /// </summary>
    public RunChoice Choice => choice;

    /// <summary>
    /// Gets the models to pick from.
    /// </summary>
    public IReadOnlyList<Choice<string?>> Models => models;

    /// <summary>
    /// Gets the versions of the picked model to pick from, the latest first.
    /// </summary>
    public IReadOnlyList<Choice<string?>> Versions => versions;

    /// <summary>
    /// Gets the effort levels to pick from.
    /// </summary>
    public IReadOnlyList<Choice<string?>> Efforts => efforts;

    /// <summary>
    /// Gets a value indicating whether there is a version to pick.
    /// </summary>
    public bool ShowVersion => versions.Count > 0;

    /// <summary>
    /// Gets a value indicating whether there is an effort to pick.
    /// </summary>
    public bool ShowEffort => efforts.Count > (hasDefault ? 1 : 0);

    /// <summary>
    /// Gets or sets the picked model.
    /// </summary>
    // A combo box writes back nothing, or what it shows, while its items change, which is no pick of the user's.
    public Choice<string?>? SelectedModel
    {
        get => models.FirstOrDefault(item => Chosen(item.Value));
        set
        {
            if (value is null || Chosen(value.Value))
            {
                return;
            }

            RunChoice next = choice with { Model = value.Value, Version = null };
            string? effort = Version(next.Model, null)?.Efforts is { Count: > 0 } levels ? levels.Nearest(next.Effort) ?? (hasDefault ? null : next.Effort) : next.Effort;
            Pick(next with { Effort = effort });
        }
    }

    /// <summary>
    /// Gets or sets the picked version, its value <see langword="null" /> for the latest.
    /// </summary>
    public Choice<string?>? SelectedVersion
    {
        get => versions.FirstOrDefault(item => item.Value == choice.Version);
        set
        {
            if (value is null || value.Value == choice.Version)
            {
                return;
            }

            RunChoice next = choice with { Version = value.Value };
            string? effort = Version(next.Model, next.Version)?.Efforts is { Count: > 0 } levels ? levels.Nearest(next.Effort) : next.Effort;
            Pick(next with { Effort = effort ?? next.Effort });
        }
    }

    /// <summary>
    /// Gets or sets the picked effort.
    /// </summary>
    public Choice<string?>? SelectedEffort
    {
        get => efforts.FirstOrDefault(item => item.Value == choice.Effort);
        set
        {
            if (value is not null && value.Value != choice.Effort)
            {
                Pick(choice with { Effort = value.Value });
            }
        }
    }

    /// <summary>
    /// Shows a choice that was made before, such as the workspace's or that of a stored message.
    /// </summary>
    /// <param name="shown">The choice.</param>
    public void Show(RunChoice shown)
    {
        choice = shown;
        Refresh();
    }

    /// <summary>
    /// Offers the models of a provider, keeping what is picked.
    /// </summary>
    /// <param name="listed">The models.</param>
    public void List(ModelCatalog listed)
    {
        catalog = listed;
        Refresh();
    }

    private void Pick(RunChoice next)
    {
        choice = next;
        Refresh();
        Changed?.Invoke();
    }

    // A model may be named by another name than the one it is listed under, such as a local one without its provider.
    private bool Chosen(string? model) => model == choice.Model || model is not null && choice.Model is not null && catalog?.Models.Named(choice.Model)?.Id == model;

    // What runs for a model and version: with no model picked, what the workspace runs.
    private AiModelVersion? Version(string? model, string? version)
        => model is not null ? catalog?.Models.Named(model)?.Version(version) : catalog?.Models.Named(catalog.Workspace?.Model)?.Version(catalog.Workspace?.Version);

    private void Refresh()
    {
        AiModel? model = catalog?.Models.Named(choice.Model);
        List<Choice<string?>> listed = [.. (catalog?.Models ?? []).Select(item => new Choice<string?>(item.Id, item.Name))];

        if (choice.Model is { } chosen && model is null)
        {
            listed.Add(new(chosen, chosen.ModelName()));
        }

        List<Choice<string?>> numbered = [];

        if (choice.Model is not null && (model?.Versions.Count > 1 || choice.Version is not null))
        {
            numbered.Add(new(null, model?.Latest.Number is { } latest ? $"Latest ({latest})" : "Latest"));
            numbered.AddRange((model?.Versions ?? []).Select(version => version.Number).OfType<string>().Select(number => new Choice<string?>(number, number)));

            if (choice.Version is { } pinned && numbered.All(item => item.Value != pinned))
            {
                numbered.Add(new(pinned, pinned));
            }
        }

        List<Choice<string?>> levels = [.. (Version(choice.Model, choice.Version)?.Efforts ?? []).Select(level => new Choice<string?>(level, level.EffortName()))];

        if (choice.Effort is { } picked && levels.All(item => item.Value != picked))
        {
            levels.Add(new(picked, picked.EffortName()));
        }

        // Copilot picks a model itself when none is named.
        Replace(ref models, hasDefault || catalog?.Service == AiService.Copilot ? [new(null, leave), .. listed] : listed, nameof(Models));
        Replace(ref versions, numbered, nameof(Versions));
        Replace(ref efforts, hasDefault ? [new(null, leave), .. levels] : levels, nameof(Efforts));
        Raise(nameof(SelectedModel));
        Raise(nameof(SelectedVersion));
        Raise(nameof(SelectedEffort));
        Raise(nameof(ShowVersion));
        Raise(nameof(ShowEffort));
    }

    // Items that are the same stay, so that an open list is not replaced under the finger.
    private void Replace(ref IReadOnlyList<Choice<string?>> field, IReadOnlyList<Choice<string?>> items, string property)
    {
        if (!field.SequenceEqual(items))
        {
            field = items;
            Raise(property);
        }
    }
}
