using CrmGuys.Dataverse.Core;

namespace CrmGuys.Dataverse.Cli;

/// <summary>
/// Asks the person at the terminal for missing values. Commands prompt only when
/// <see cref="CanPrompt"/> is <see langword="true"/>, and every value they prompt for can also be
/// given as an option.
/// </summary>
internal interface IPrompter
{
    /// <summary>Gets a value indicating whether a person can answer: standard input is a terminal.</summary>
    bool CanPrompt { get; }

    /// <summary>Asks for a text.</summary>
    /// <param name="question">The question.</param>
    /// <param name="defaultValue">The answer taken when the person enters nothing, or <see langword="null"/> to insist on an answer.</param>
    /// <returns>The trimmed answer.</returns>
    string Ask(string question, string? defaultValue = null);

    /// <summary>Asks the person to pick one of several choices.</summary>
    /// <param name="question">The question.</param>
    /// <param name="choices">The choices, shown numbered from 1.</param>
    /// <returns>The index of the picked choice.</returns>
    int Choose(string question, IReadOnlyList<string> choices);

    /// <summary>Asks a yes-or-no question.</summary>
    /// <param name="question">The question.</param>
    /// <param name="defaultValue">The answer taken when the person enters nothing.</param>
    /// <returns><see langword="true"/> for yes.</returns>
    bool Confirm(string question, bool defaultValue);
}

/// <summary>Prompts on standard error and reads answers from standard input.</summary>
internal sealed class ConsolePrompter : IPrompter
{
    /// <inheritdoc/>
    public bool CanPrompt => !Console.IsInputRedirected;

    /// <inheritdoc/>
    public string Ask(string question, string? defaultValue = null)
    {
        while (true)
        {
            Console.Error.Write(defaultValue is null ? $"{question}: " : $"{question} [{defaultValue}]: ");
            var answer = ReadLine().Trim();
            if (answer.Length > 0)
            {
                return answer;
            }

            if (defaultValue is not null)
            {
                return defaultValue;
            }
        }
    }

    /// <inheritdoc/>
    public int Choose(string question, IReadOnlyList<string> choices)
    {
        Console.Error.WriteLine(question);
        for (var i = 0; i < choices.Count; i++)
        {
            Console.Error.WriteLine($"  {i + 1}. {choices[i]}");
        }

        while (true)
        {
            var answer = Ask("Number");
            if (int.TryParse(answer, out var number) && number >= 1 && number <= choices.Count)
            {
                return number - 1;
            }

            Console.Error.WriteLine($"Enter a number from 1 to {choices.Count}.");
        }
    }

    /// <inheritdoc/>
    public bool Confirm(string question, bool defaultValue)
    {
        while (true)
        {
            Console.Error.Write($"{question} [{(defaultValue ? "Y/n" : "y/N")}]: ");
            var answer = ReadLine().Trim().ToLowerInvariant();
            switch (answer)
            {
                case "":
                    return defaultValue;
                case "y" or "yes":
                    return true;
                case "n" or "no":
                    return false;
            }
        }
    }

    // end of input means nobody is there to answer
    private static string ReadLine() =>
        Console.In.ReadLine() ?? throw new InputException("Standard input ended before the question was answered.");
}
