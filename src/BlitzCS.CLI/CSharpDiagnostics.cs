using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BlitzCS.CLI;

internal static class CSharpDiagnostics
{
    internal static string Errors(IEnumerable<Diagnostic> diagnostics) =>
        string.Join(Environment.NewLine, diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(Format));

    private static string Format(Diagnostic diagnostic)
    {
        var message = diagnostic.ToString();
        if (diagnostic.Id is not ("CS0117" or "CS0400" or "CS0432") || diagnostic.Location.SourceTree is not { } tree)
            return message;

        var node = tree.GetRoot().FindToken(diagnostic.Location.SourceSpan.Start).Parent;
        var qualifier = node?.FirstAncestorOrSelf<AliasQualifiedNameSyntax>();
        if (diagnostic.Id is "CS0400" or "CS0432" &&
            qualifier is { Parent: MemberAccessExpressionSyntax qualified } && qualified.Expression == qualifier &&
            qualifier.Alias.Identifier.ValueText.Equals("global", StringComparison.OrdinalIgnoreCase) &&
            qualifier.Name.Identifier.ValueText.Equals("BB", StringComparison.OrdinalIgnoreCase))
            return $"{message} [Use 'global::BB.{qualified.Name.Identifier.Text}' with lowercase 'global' and uppercase 'BB'.]";

        if (diagnostic.Id == "CS0117" && node?.FirstAncestorOrSelf<MemberAccessExpressionSyntax>() is { } access &&
            access.Expression is IdentifierNameSyntax { Identifier.Text: "BB" } or
                AliasQualifiedNameSyntax { Alias.Identifier.Text: "global", Name.Identifier.Text: "BB" })
            return $"{message} [Check that the BASIC variable or function is in scope. Use lowercase names for BASIC globals.]";

        return message;
    }
}
