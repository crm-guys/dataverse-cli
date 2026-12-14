namespace CrmGuys.Dataverse.Cli;

/// <summary>Writes rows as left-aligned columns separated by two spaces, with a header row.</summary>
internal sealed class TextTable
{
    private readonly string[] _headers;
    private readonly List<string[]> _rows = [];

    /// <summary>Creates a table with the given column headers.</summary>
    /// <param name="headers">The column headers.</param>
    internal TextTable(params string[] headers) => _headers = headers;

    /// <summary>Adds a row; a <see langword="null"/> cell is written empty.</summary>
    /// <param name="cells">One cell per column.</param>
    /// <exception cref="ArgumentException">The number of cells differs from the number of columns.</exception>
    internal void Add(params string?[] cells)
    {
        if (cells.Length != _headers.Length)
        {
            throw new ArgumentException($"Expected {_headers.Length} cells, got {cells.Length}.", nameof(cells));
        }

        _rows.Add([.. cells.Select(c => c ?? string.Empty)]);
    }

    /// <summary>Writes the header and all rows.</summary>
    /// <param name="writer">The writer.</param>
    internal void Write(TextWriter writer)
    {
        var widths = _headers.Select((h, i) => _rows.Select(r => r[i].Length).Append(h.Length).Max()).ToArray();
        foreach (var row in _rows.Prepend(_headers))
        {
            var cells = row.Select((cell, i) => i == row.Length - 1 ? cell : cell.PadRight(widths[i]));
            writer.WriteLine(string.Join("  ", cells).TrimEnd());
        }
    }
}
