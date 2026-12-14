namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>Writes values into OData query options.</summary>
internal static class ODataLiteral
{
    /// <summary>Quotes a string for an OData filter and escapes it for the query string.</summary>
    /// <param name="value">The string.</param>
    /// <returns>The quoted, escaped literal, for example <c>'it''s'</c> escaped for a URL.</returns>
    internal static string String(string value) =>
        Uri.EscapeDataString("'" + value.Replace("'", "''", StringComparison.Ordinal) + "'");
}
