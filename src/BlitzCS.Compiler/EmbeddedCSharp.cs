using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace BlitzCS.Compiler;

internal static class EmbeddedCSharp
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.CSharp14);

    internal static IEnumerable<CSharp> Split(Token block)
    {
        var tree = CSharpSyntaxTree.ParseText(block.Text, ParseOptions);
        var root = tree.GetCompilationUnitRoot();
        var fileItems = new List<(SyntaxNode Node, CSharpPart Part)>();
        fileItems.AddRange(root.Externs.Select(node => ((SyntaxNode)node, CSharpPart.ExternAlias)));
        fileItems.AddRange(root.Usings.Select(node => ((SyntaxNode)node,
            node.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword) ? CSharpPart.GlobalUsing : CSharpPart.Using)));
        fileItems.AddRange(root.AttributeLists.Select(node => ((SyntaxNode)node, CSharpPart.Attribute)));

        foreach (var (node, part) in fileItems)
            yield return new CSharp(block.Text[node.Span.Start..node.Span.End], part, PositionAt(node.Span));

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

        SourcePosition PositionAt(TextSpan span)
        {
            var location = tree.GetLineSpan(span).StartLinePosition;
            return new(block.Position.Line + location.Line,
                (location.Line == 0 ? block.Position.Column : 1) + location.Character, block.Position.File);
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
