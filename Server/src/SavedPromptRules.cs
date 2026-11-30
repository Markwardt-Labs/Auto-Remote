namespace Markwardt.AutoRemote.Server;

/// <summary>
/// What saved prompts must be like to be kept, in the environment and in a workspace alike.
/// </summary>
internal static class SavedPromptRules
{
    extension(IReadOnlyList<SavedPrompt> prompts)
    {
        /// <summary>
        /// Makes the list as it is kept: names and prompts trimmed, a name on one line, entries without either left out, and every entry with an identifier of its own.
        /// </summary>
        /// <returns>The list as it is kept, in the same order.</returns>
        /// <exception cref="RequestException">An entry has no name or no prompt, one of them is too long, or there are too many entries.</exception>
        public IReadOnlyList<SavedPrompt> Checked()
        {
            int mostPrompts = 100;
            int longestName = 100;
            int longestPrompt = 100000;
            List<SavedPrompt> kept = [];
            HashSet<Guid> taken = [];

            foreach (SavedPrompt entry in prompts.OfType<SavedPrompt>())
            {
                string name = string.Join(' ', (entry.Name ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
                string prompt = (entry.Prompt ?? string.Empty).Trim();

                if (name.Length == 0 && prompt.Length == 0)
                {
                    continue;
                }

                if (name.Length == 0 || prompt.Length == 0)
                {
                    throw new RequestException(name.Length == 0 ? "Every saved prompt needs a name." : $"The saved prompt \"{name}\" needs a prompt.");
                }

                if (name.Length > longestName)
                {
                    throw new RequestException($"The name of a saved prompt is longer than {longestName} characters.");
                }

                if (prompt.Length > longestPrompt)
                {
                    throw new RequestException($"The saved prompt \"{name}\" is longer than {longestPrompt} characters.");
                }

                Guid id = entry.Id != Guid.Empty && !taken.Contains(entry.Id) ? entry.Id : Guid.NewGuid();
                taken.Add(id);
                kept.Add(new SavedPrompt { Id = id, Name = name, Prompt = prompt });
            }

            return kept.Count <= mostPrompts ? kept : throw new RequestException($"There can be at most {mostPrompts} saved prompts in one list.");
        }
    }
}
