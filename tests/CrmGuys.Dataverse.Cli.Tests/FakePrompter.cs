namespace CrmGuys.Dataverse.Cli.Tests;

/// <summary>Answers prompts from a queue and records the questions; by default nobody can answer.</summary>
internal sealed class FakePrompter : IPrompter
{
    private readonly Queue<string> _answers = new();

    public bool CanPrompt { get; set; }

    public List<string> Questions { get; } = [];

    public FakePrompter Answer(params string[] answers)
    {
        CanPrompt = true;
        foreach (var answer in answers)
        {
            _answers.Enqueue(answer);
        }

        return this;
    }

    public string Ask(string question, string? defaultValue = null)
    {
        var answer = Next(question);
        return answer.Length == 0 && defaultValue is not null ? defaultValue : answer;
    }

    public int Choose(string question, IReadOnlyList<string> choices)
    {
        var answer = Next($"{question} [{string.Join(" | ", choices)}]");
        var index = choices.ToList().FindIndex(c => c.Contains(answer, StringComparison.Ordinal));
        return index >= 0 ? index : throw new InvalidOperationException($"No choice matches '{answer}': {string.Join(", ", choices)}");
    }

    public bool Confirm(string question, bool defaultValue)
    {
        var answer = Next(question);
        return answer.Length == 0 ? defaultValue : answer is "y" or "yes";
    }

    private string Next(string question)
    {
        Questions.Add(question);
        Assert.True(CanPrompt, $"Prompted although nobody can answer: {question}");
        return _answers.Count > 0 ? _answers.Dequeue() : throw new InvalidOperationException($"No answer queued for: {question}");
    }
}
