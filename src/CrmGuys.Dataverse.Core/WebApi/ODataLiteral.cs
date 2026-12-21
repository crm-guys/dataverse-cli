using System.Text;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>Writes values into OData query options.</summary>
internal static class ODataLiteral
{
    /// <summary>Quotes a string for an OData filter and escapes it for the query string.</summary>
    /// <param name="value">The string.</param>
    /// <returns>The quoted, escaped literal, for example <c>'it''s'</c> escaped for a URL.</returns>
    internal static string String(string value) =>
        Uri.EscapeDataString("'" + value.Replace("'", "''", StringComparison.Ordinal) + "'");

    /// <summary>
    /// Quotes a string for <c>contains</c>, <c>startswith</c> or <c>endswith</c>. Dataverse runs these as SQL LIKE,
    /// so <c>%</c>, <c>_</c> and <c>[</c> are put in brackets to match themselves instead of acting as wildcards.
    /// </summary>
    /// <param name="value">The text to search for.</param>
    /// <returns>The quoted, escaped literal, for example <c>'cts[_]core'</c> escaped for a URL.</returns>
    internal static string SearchText(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is '%' or '_' or '[')
            {
                text.Append('[').Append(c).Append(']');
            }
            else
            {
                text.Append(c);
            }
        }

        return String(text.ToString());
    }
}
