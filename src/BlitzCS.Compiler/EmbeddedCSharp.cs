using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace BlitzCS.Compiler;

internal static class EmbeddedCSharp
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.CSharp14);

    internal static IEnumerable<CSharp> Split(Token block, string sourcePath)
    {
        var tree = CSharpSyntaxTree.ParseText(block.Text, ParseOptions);
        var root = tree.GetCompilationUnitRoot();
        CheckGlobalQualifier(block, sourcePath, tree, root);
        var fileItems = new List<(SyntaxNode Node, CSharpPart Part)>();
        fileItems.AddRange(root.Externs.Select(node => ((SyntaxNode)node, CSharpPart.ExternAlias)));
        fileItems.AddRange(root.Usings.Select(node => ((SyntaxNode)node,
            node.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword) ? CSharpPart.GlobalUsing : CSharpPart.Using)));
        fileItems.AddRange(root.AttributeLists.Select(node => ((SyntaxNode)node, CSharpPart.Attribute)));

        foreach (var (node, part) in fileItems)
            yield return new CSharp(block.Text[node.Span.Start..node.Span.End], part, PositionAt(tree, block.Position, node.Span));

        var declarations = root.Members.Where(node => node is not GlobalStatementSyntax).ToArray();
        var statements = root.Members.OfType<GlobalStatementSyntax>().ToArray();
        if (declarations.Length > 0)
        {
            var source = Mask(block.Text, fileItems.Select(item => item.Node.Span).Concat(statements.Select(node => node.Span)));
            // Keep generated BB/BlitzProgram types outside a user file-scoped namespace.
            if (declarations.FirstOrDefault() is FileScopedNamespaceDeclarationSyntax ns)
            {
                source[ns.SemicolonToken.SpanStart] = '{';
                yield return new CSharp(new string(source) + "\n}", CSharpPart.Declaration, block.Position);
            }
            else
                yield return new CSharp(new string(source), CSharpPart.Declaration, block.Position);
        }
        if (statements.Length > 0 || fileItems.Count == 0 && declarations.Length == 0)
        {
            var source = Mask(block.Text, fileItems.Select(item => item.Node.Span).Concat(declarations.Select(node => node.Span)));
            yield return new CSharp(new string(source), CSharpPart.Inline, block.Position);
        }
    }

    private static void CheckGlobalQualifier(Token block, string sourcePath, SyntaxTree tree, CompilationUnitSyntax root)
    {
        if (!root.ContainsDiagnostics || !block.Text.Contains("global", StringComparison.Ordinal))
            return;

        var syntaxErrors = root.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
            diagnostic.Id is "CS1002" or "CS1003").ToArray();
        if (syntaxErrors.Length == 0) return;

        var tokens = SyntaxFactory.ParseTokens(block.Text, options: ParseOptions).ToArray();
        for (var i = 0; i + 4 < tokens.Length; i++)
        {
            if (tokens[i].Text != "global" || !tokens[i + 1].IsKind(SyntaxKind.ColonToken) ||
                !tokens[i + 2].ValueText.Equals("BB", StringComparison.OrdinalIgnoreCase) ||
                !tokens[i + 3].IsKind(SyntaxKind.DotToken) || !tokens[i + 4].IsKind(SyntaxKind.IdentifierToken))
                continue;

            // A single colon is valid in labels and named arguments. Only suggest a fix
            // when Roslyn reports a syntax error at this qualifier.
            var colon = tokens[i + 1];
            var end = tokens[i + 3].SpanStart;
            if (!syntaxErrors.Any(diagnostic => diagnostic.Location.SourceSpan.Start >= colon.SpanStart &&
                diagnostic.Location.SourceSpan.Start <= end))
                continue;

            var position = PositionAt(tree, block.Position, colon.Span);
            throw new BasicDiagnosticException(position.File ?? sourcePath, position.Line, position.Column,
                $"Expected two colons after 'global'. Use 'global::BB.{tokens[i + 4].Text}'.", "BCS1020");
        }
    }

    private static SourcePosition PositionAt(SyntaxTree tree, SourcePosition block, TextSpan span)
    {
        var location = tree.GetLineSpan(span).StartLinePosition;
        return new(block.Line + location.Line,
            (location.Line == 0 ? block.Column : 1) + location.Character, block.File);
    }

    internal static string BindLocalReferences(CSharp block, string? currentFunction, string sourcePath,
        Func<string, bool, string?> resolveStorage)
    {
        var code = block.Code;
        if (!code.Contains("BB", StringComparison.Ordinal)) return code;

        var tree = CSharpSyntaxTree.ParseText(code, ParseOptions);
        var changes = new List<TextChange>();
        foreach (var access in tree.GetRoot().DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            if (access.Name is not IdentifierNameSyntax { Identifier.IsMissing: false } name ||
                access.OperatorToken.IsMissing)
                continue;

            string? qualifier;
            switch (access.Expression)
            {
                case IdentifierNameSyntax { Identifier.Text: "BB" }:
                    qualifier = null;
                    break;
                case AliasQualifiedNameSyntax { Alias.Identifier.Text: "BB", Name: IdentifierNameSyntax function }:
                    qualifier = function.Identifier.ValueText;
                    if (!string.Equals(currentFunction, qualifier, StringComparison.OrdinalIgnoreCase))
                        throw Error(function.Span, $"BB::{qualifier} can only access locals inside BASIC function '{qualifier}'.", "BCS1021");
                    break;
                default:
                    continue;
            }

            var identifier = name.Identifier.ValueText;
            if (qualifier is null && identifier is ("Types" or "Arrays") &&
                access.Parent is MemberAccessExpressionSyntax qualified && qualified.Expression == access)
                continue;

            var isUnqualifiedCall = qualifier is null && access.Parent is InvocationExpressionSyntax call && call.Expression == access;
            if (resolveStorage(identifier, isUnqualifiedCall) is not { } storage)
            {
                if (qualifier is not null)
                    throw Error(name.Span, $"No local variable or parameter '{identifier}' is in scope in BASIC function '{qualifier}'.", "BCS1022");
                continue;
            }

            if (access.Parent is ArgumentSyntax
                {
                    Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } arguments
                } && arguments.Arguments.Count == 1 &&
                invocation.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" })
            {
                // The lowered storage slot is an implementation detail, including inside nameof.
                var literal = SyntaxFactory.Literal(identifier).Text;
                var lineBreaks = new string(code[invocation.Span.Start..invocation.Span.End]
                    .Where(character => character is '\r' or '\n').ToArray());
                changes.Add(new(invocation.Span, literal + lineBreaks));
            }
            else if (storage.Length <= access.Span.Length &&
                access.DescendantTokens().Sum(token => token.Span.Length) == access.Span.Length)
            {
                // Keep the following source columns stable when there is no trivia between tokens.
                changes.Add(new(access.Span, storage.PadLeft(access.Span.Length)));
            }
            else
            {
                // Preserve comments and line breaks between tokens in a qualified access.
                foreach (var token in access.Expression.DescendantTokens())
                    changes.Add(new(token.Span, new string(' ', token.Span.Length)));
                changes.Add(new(access.OperatorToken.Span, " "));
                changes.Add(new(name.Span, storage));
            }
        }

        return changes.Count == 0 ? code : tree.GetText().WithChanges(changes).ToString();

        BasicDiagnosticException Error(TextSpan span, string message, string code)
        {
            var position = PositionAt(tree, block.Position, span);
            return new(position.File ?? sourcePath, position.Line, position.Column, message, code);
        }
    }

    // Retain original line and column positions and the trivia around each fragment.
    private static char[] Mask(string text, IEnumerable<TextSpan> spans)
    {
        var result = text.ToCharArray();
        foreach (var span in spans)
            for (var offset = span.Start; offset < span.End; offset++)
                if (!char.IsWhiteSpace(result[offset])) result[offset] = ' ';
        return result;
    }

    internal static IEnumerable<CSharp> FileParts(IEnumerable<CSharp> parts) =>
        parts.Where(part => part.IsModule)
            .Append(new CSharp("global using global::System;", CSharpPart.GlobalUsing, new(1, 1)))
            .OrderBy(part => part.Part);
}
