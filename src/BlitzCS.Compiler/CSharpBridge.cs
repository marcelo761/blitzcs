using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BlitzCS.Compiler;

// Compile-time symbol binding only: module code is never loaded or executed here.
internal sealed class CSharpBridge
{
    private static readonly Lazy<MetadataReference[]> References = new(() =>
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new InvalidOperationException("The host runtime does not expose platform references."))
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray());
    private readonly CSharpCompilation compilation;
    private readonly string sourcePath;
    private readonly Dictionary<string, ValueType> managedTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<(ValueType From, ValueType To), bool> referenceConversions = new();

    internal CSharpBridge(IReadOnlyList<Statement> statements, string sourcePath, ExternalFunctionRegistry? externals = null)
    {
        this.sourcePath = sourcePath;
        var source = new StringBuilder();
        foreach (var part in EmbeddedCSharp.FileParts(statements.OfType<CSharp>()))
            source.AppendLine(part.Code);
        // Real shapes of BB.Types and BB.Arrays, so modules that use them in signatures or bodies bind during call resolution.
        var typeDeclarations = new List<TypeDeclaration>();
        var seenTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in statements.OfType<TypeDeclaration>())
            if (seenTypes.Add(type.Name)) typeDeclarations.Add(type);
        var dims = CollectDims(statements);
        var hasVectors = HasFixedVectors(statements);
        if (hasVectors)
            source.AppendLine(VectorRuntime.Source);
        if (typeDeclarations.Count > 0)
            source.AppendLine(ObjectRuntime.Source);
        if (dims.Count > 0)
            source.AppendLine(ArrayRuntime.Source);
        source.AppendLine("public static partial class BB {");
        if (typeDeclarations.Count > 0)
        {
            source.AppendLine("public static partial class Types {");
            foreach (var type in typeDeclarations)
            {
                source.AppendLine($"public sealed class @{type.Name} : __BlitzObject {{");
                source.AppendLine($"internal static @{type.Name} New() => default;");
                source.AppendLine($"internal static @{type.Name} First() => default;");
                source.AppendLine($"internal static @{type.Name} Last() => default;");
                source.AppendLine($"internal static @{type.Name} After(@{type.Name} value) => default;");
                source.AppendLine($"internal static @{type.Name} Before(@{type.Name} value) => default;");
                source.AppendLine($"internal static void Delete(@{type.Name} value) {{ }}");
                source.AppendLine("internal static void DeleteEach() { }");
                source.AppendLine($"internal static global::System.Collections.Generic.IEnumerable<@{type.Name}> Each() => global::System.Array.Empty<@{type.Name}>();");
                source.AppendLine($"internal static int Handle(@{type.Name} value) => 0;");
                source.AppendLine($"internal static @{type.Name} Object(int handle) => default;");
                source.AppendLine("internal override void ClearFields() { }");
                var seenFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var field in type.Fields)
                {
                    var fieldName = Primitive.Name(field.Name);
                    if (!seenFields.Add(fieldName)) continue;
                    var fieldType = Primitive.Type(field.Name);
                    if (field.Bound is not null) fieldType = ValueType.Vector(fieldType, 1);
                    source.AppendLine($"internal {Primitive.CSharp(fieldType)} @{fieldName};");
                }
                source.AppendLine("}");
            }
            source.AppendLine("}");
        }
        if (dims.Count > 0)
        {
            source.AppendLine("internal static class Arrays {");
            foreach (var (name, type) in dims)
                source.AppendLine($"internal static __BlitzArray<{Primitive.CSharp(type)}> @{name} => default;");
            source.AppendLine("}");
        }
        foreach (var global in statements.OfType<Declaration>().Where(d => d.IsGlobal && d.Bound is null))
            source.AppendLine($"internal static {Primitive.CSharp(Primitive.Type(global.Name))} @{Primitive.Name(global.Name)};");
        foreach (var function in statements.OfType<Function>())
            source.AppendLine($"internal static {Primitive.CSharp(Primitive.Type(function.Name))} @{Primitive.Name(function.Name)}({string.Join(",", function.Parameters.Select((p,i) => $"{Primitive.CSharp(Primitive.Type(p))} v{i}"))}) => default;");
        source.AppendLine("}");
        compilation = CSharpCompilation.Create("BlitzBridgeProbe", [CSharpSyntaxTree.ParseText(source.ToString(), new CSharpParseOptions(LanguageVersion.CSharp14))], References.Value.Concat((externals?.ReferencePaths ?? []).Select(path => MetadataReference.CreateFromFile(path))),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    internal ValueType BindType(string name, SourcePosition at)
    {
        if (managedTypes.TryGetValue(name, out var cached)) return cached;
        var (model, expression) = ProbeExpression($"default({name})");
        var type = model.GetTypeInfo(expression).Type;
        if (type is null or INamedTypeSymbol { IsStatic: true } || Map(type) is not { IsManaged: true } result ||
            model.GetDiagnostics(expression.Span).Any(d => d.Severity == DiagnosticSeverity.Error))
            throw new BasicDiagnosticException(at.File ?? sourcePath, at.Line, at.Column,
                $"'{name}' must name an accessible C# class, interface, delegate or array type (value types such as bool, double, long, struct, Nullable<T>, ValueTuple and System.Object belong in <?cs ?>).", "BCS1001");
        managedTypes.Add(name, result);
        return result;
    }

    internal bool HasReferenceConversion(ValueType from, ValueType to)
    {
        if (from == to) return true;
        if (referenceConversions.TryGetValue((from, to), out var cached)) return cached;
        var conversion = ClassifyReferenceConversion(from, to);
        var result = conversion.IsImplicit && conversion.IsReference;
        referenceConversions.Add((from, to), result);
        return result;
    }

    internal IrExpression BindCast(CSharpCast cast, IrExpression value)
    {
        var target = BindType(cast.TypeName, cast.Position);
        if (value.Type == ValueType.Null) return new IrObjectOperation("null", target, null, "");
        if (value.Type == target) return value;
        if (value.Type.IsManaged && !value.Type.IsVector && ClassifyReferenceConversion(value.Type, target).IsReference)
            return new IrConvert(value, target);
        throw new BasicDiagnosticException(cast.Position.File ?? sourcePath, cast.Position.Line, cast.Position.Column,
            $"Cannot cast {value.Type} to {target}.", "BCS1002");
    }

    private Conversion ClassifyReferenceConversion(ValueType from, ValueType to)
    {
        var (model, expression) = ProbeExpression($"({Primitive.CSharp(to)}){DefaultArgument(from)}");
        var cast = (CastExpressionSyntax)expression;
        var source = model.GetTypeInfo(cast.Expression).Type!;
        var target = model.GetTypeInfo(cast.Type).Type!;
        return ((CSharpCompilation)model.Compilation).ClassifyConversion(source, target);
    }

    internal IrCall BindInstanceCall(Call call, IReadOnlyList<IrExpression> arguments, IrExpression? receiver)
    {
        BasicDiagnosticException Error(string message, string code) => new(call.Position.File ?? sourcePath, call.Position.Line, call.Position.Column, message, code);
        if (receiver is not null) RequireReceiver(receiver, call.Position);
        if (arguments.Any(a => a.Type.IsVector)) throw Error("Blitz arrays cannot cross the C# bridge; pass their elements.", "BCS1003");
        var type = call.IsConstructor ? BindType(call.Name, call.Position) : default;
        var target = call.IsConstructor ? $"new {type.Name}" : $"{DefaultArgument(receiver!.Type)}.{call.Name}";
        // Use typed parameters so BASIC Integer values cannot trigger C# literal narrowing.
        var parameters = new List<string>();
        var probeArguments = new string[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            probeArguments[i] = argument.Type == ValueType.Null ? "null" : $"arg{i}";
            if (argument.Type != ValueType.Null)
                parameters.Add($"{Primitive.CSharp(argument.Type)} arg{i}");
        }
        var (model, expression) = ProbeExpression($"{target}({string.Join(", ", probeArguments)})",
            asStatement: true, parameters: string.Join(", ", parameters));
        var diagnostics = model.GetDiagnostics(expression.Span).Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (model.GetSymbolInfo(expression).Symbol is not IMethodSymbol method || diagnostics.Length != 0 || method.IsStatic)
            throw Error($"Cannot resolve C# {(call.IsConstructor ? "constructor" : "instance call")} '{call.Name}'. {string.Join(" ", diagnostics.Select(d => d.GetMessage()))}",
                call.IsConstructor ? "BCS1005" : "BCS1006");
        var result = call.IsConstructor ? type : method.ReturnsVoid ? ValueType.Void : MapReadable(method.ReturnType);
        if (result is null) throw Error($"C# call '{call.Name}' returns unsupported type '{method.ReturnType.ToDisplayString()}'.", "BCS1009");
        return new(call.IsConstructor ? type.Name : call.Name, arguments, true, result.Value, receiver, call.IsConstructor, UsesCSharpOverloads: true);
    }

    private void RequireReceiver(IrExpression receiver, SourcePosition at)
    {
        if (!receiver.Type.IsManaged || receiver.Type.IsVector)
            throw new BasicDiagnosticException(at.File ?? sourcePath, at.Line, at.Column, "C# instance access requires a C# reference.", "BCS1004");
    }

    private static string DefaultArgument(ValueType type) => type == ValueType.Null ? "null" : $"default({Primitive.CSharp(type)})";

    private (SemanticModel Model, ExpressionSyntax Expression) ProbeExpression(string expression, bool asStatement = false, string parameters = "")
    {
        var source = $"internal static class __BlitzProbe {{ static void Probe({parameters}) {{ {(asStatement ? "" : "_ = ")}{expression}; }} }}";
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14));
        var probe = compilation.AddSyntaxTrees(tree);
        var statement = tree.GetRoot().DescendantNodes().OfType<ExpressionStatementSyntax>().Single().Expression;
        return (probe.GetSemanticModel(tree), asStatement ? statement : ((AssignmentExpressionSyntax)statement).Right);
    }

    internal IrCall Bind(Call call, IReadOnlyList<IrExpression> arguments)
    {
        BasicDiagnosticException Error(string message, string code) => new(call.Position.File ?? sourcePath, call.Position.Line, call.Position.Column, message, code);
        if (arguments.Any(a => a.Type.IsVector)) throw Error("Blitz arrays cannot cross the C# bridge; pass their elements.", "BCS1003");
        if (SplitStaticChain(call.Name, call.Position) is { } chain)
            return BindInstanceCall(call with { Name = chain.LeafName }, arguments, chain.Receiver);
        // Typed defaults deliberately prevent C# constant-expression narrowing and null overload ambiguity.
        var source = $"internal static class __BlitzProbe {{ static void Probe() {{ global::{call.Name}({string.Join(",", arguments.Select(a => DefaultArgument(a.Type)))}); }} }}";
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14));
        var probe = compilation.AddSyntaxTrees(tree);
        var invocation = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Single();
        var model = probe.GetSemanticModel(tree);
        var within = model.GetEnclosingSymbol(invocation.SpanStart)!.ContainingType;
        var candidates = model.GetMemberGroup(invocation.Expression).OfType<IMethodSymbol>()
            .Where(method => method.IsStatic && !method.IsGenericMethod &&
                probe.IsSymbolAccessibleWithin(method, within) &&
                method.Parameters.Length >= arguments.Count &&
                method.Parameters.Take(arguments.Count).All(p => p.RefKind == RefKind.None && !p.IsParams) &&
                method.Parameters.Skip(arguments.Count).All(p => p.IsOptional && p.RefKind == RefKind.None && !p.IsParams))
            .Select(method => (
                Method: method,
                Costs: method.Parameters.Take(arguments.Count).Select((p, i) =>
                {
                    var type = Map(p.Type);
                    return type == arguments[i].Type ? 0
                        : arguments[i].Type == ValueType.Null && type?.IsObject == true ? 0
                        : arguments[i].Type == ValueType.Integer && type == ValueType.Float ? 1
                        : type is { IsManaged: true } managed && arguments[i].Type.IsObject &&
                            HasReferenceConversion(arguments[i].Type, managed) ? 1 : 2;
                }).ToArray(),
                Omitted: method.Parameters.Length - arguments.Count))
            .Where(candidate => candidate.Costs.All(cost => cost < 2)).ToArray();
        // An overload wins only if it is no worse in every argument and better in one.
        // Summing promotions would incorrectly pick a winner for incomparable signatures.
        var best = candidates.Where(candidate => !candidates.Any(other =>
            other.Costs.Zip(candidate.Costs).All(pair => pair.First <= pair.Second) &&
            other.Costs.Zip(candidate.Costs).Any(pair => pair.First < pair.Second))).ToArray();
        if (best.Length > 1)
        {
            var minOmitted = best.Min(candidate => candidate.Omitted);
            best = best.Where(candidate => candidate.Omitted == minOmitted).ToArray();
        }
        if (best.Length > 1 && arguments.Any(a => a.Type.IsManaged) &&
            model.GetSymbolInfo(invocation).Symbol is IMethodSymbol preferred)
        {
            var selected = best.Where(candidate => SymbolEqualityComparer.Default.Equals(candidate.Method, preferred)).ToArray();
            if (selected.Length != 0) best = selected;
        }
        if (best.Length > 1) throw Error($"Ambiguous C# static call '{call.Name}' for the supplied argument types.", "BCS1007");
        if (best.Length == 0)
        {
            var detail = string.Join(" ", model.GetDiagnostics(invocation.Span).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.GetMessage()));
            throw Error($"Cannot resolve C# static call '{call.Name}'. Expected an accessible non-generic static method with compatible BASIC or C# reference arguments or Integer-to-Float promotion; use Int, Float or Str explicitly. {detail}", "BCS1008");
        }
        var method = best[0].Method;
        var converted = new IrExpression[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
        {
            var type = Map(method.Parameters[i].Type)!.Value;
            converted[i] = arguments[i].Type == type ? arguments[i]
                : arguments[i].Type == ValueType.Null ? new IrObjectOperation("null", type, null, "")
                : new IrConvert(arguments[i], type);
        }
        // A void method is a statement: binding refuses its use as a value.
        var result = method.ReturnsVoid ? ValueType.Void : MapReadable(method.ReturnType);
        if (result is null) throw Error($"C# call '{call.Name}' returns unsupported type '{method.ReturnType.ToDisplayString()}'; expected int, float, string, a BB.Types class or a supported C# reference.", "BCS1009");
        return new(call.Name, converted, true, result.Value);
    }

    internal IrCSharpMember BindMemberRead(CSharpMemberAccess access, IrExpression? receiver)
    {
        BasicDiagnosticException Error(string message, string code) => new(access.Position.File ?? sourcePath, access.Position.Line, access.Position.Column, message, code);
        if (receiver is null && SplitStaticChain(access.Name, access.Position) is { } chain)
            return BindMemberRead(new CSharpMemberAccess(chain.LeafName, access.Position), chain.Receiver);
        if (receiver is not null) RequireReceiver(receiver, access.Position);
        var (probe, within, symbolInfo, diagnostics) = ProbeMember(access.Name, receiver);
        var symbol = symbolInfo.Symbol ?? (symbolInfo.CandidateSymbols.Length == 1 ? symbolInfo.CandidateSymbols[0] : null);
        if (symbol is IFieldSymbol field)
        {
            if (field.IsStatic != (receiver is null)) throw Error($"Access C# field '{access.Name}' {(field.IsStatic ? "through its declaring type" : "through an instance; it must be static for access through a type")}.", "BCS1012");
            if (!probe.IsSymbolAccessibleWithin(field, within))
                throw Error($"Cannot access C# field '{access.Name}': member is not accessible.", "BCS1010");
            var type = MapReadable(field.Type);
            if (type is null)
                throw Error($"C# member '{access.Name}' has unsupported type '{field.Type.ToDisplayString()}'; expected int, float, string, a BB.Types class or a supported C# reference.", "BCS1015");
            return new IrCSharpMember(access.Name, type.Value, receiver);
        }
        if (symbol is IPropertySymbol prop)
        {
            if (prop.IsStatic != (receiver is null)) throw Error($"Access C# property '{access.Name}' {(prop.IsStatic ? "through its declaring type" : "through an instance; it must be static for access through a type")}.", "BCS1012");
            if (prop.IsIndexer || !probe.IsSymbolAccessibleWithin(prop, within))
                throw Error($"Cannot access C# property '{access.Name}': member is not accessible.", "BCS1010");
            if (prop.GetMethod is null || !probe.IsSymbolAccessibleWithin(prop.GetMethod, within))
                throw Error($"C# property '{access.Name}' does not have an accessible getter.", "BCS1013");
            var type = MapReadable(prop.Type);
            if (type is null)
                throw Error($"C# member '{access.Name}' has unsupported type '{prop.Type.ToDisplayString()}'; expected int, float, string, a BB.Types class or a supported C# reference.", "BCS1015");
            return new IrCSharpMember(access.Name, type.Value, receiver);
        }
        if (symbol is IMethodSymbol || symbolInfo.CandidateSymbols.OfType<IMethodSymbol>().Any())
            throw Error($"C# member '{access.Name}' is a method; add '()' to call it via CS::.", "BCS1011");
        if (symbolInfo.CandidateSymbols.OfType<IFieldSymbol>().Any(f => !f.IsStatic)
            || symbolInfo.CandidateSymbols.OfType<IPropertySymbol>().Any(p => !p.IsStatic))
            throw Error($"C# member '{access.Name}' must be static to access via CS::.", "BCS1012");
        var detail = string.Join(" ", diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.GetMessage()));
        throw Error($"Cannot resolve C# field or property '{access.Name}'. Expected an accessible field or readable property. {detail}", "BCS1010");
    }

    internal IrCSharpMemberAssign BindMemberWrite(CSharpMemberAssignment assignment, IrExpression value, IrExpression? receiver)
    {
        BasicDiagnosticException Error(string message, string code) => new(assignment.Position.File ?? sourcePath, assignment.Position.Line, assignment.Position.Column, message, code);
        if (value.Type.IsVector) throw Error("Blitz arrays cannot cross the C# bridge; pass their elements.", "BCS1003");
        if (receiver is null && SplitStaticChain(assignment.Target.Name, assignment.Position) is { } chain)
            return BindMemberWrite(new CSharpMemberAssignment(new CSharpMemberAccess(chain.LeafName, assignment.Position), assignment.Value, assignment.Position), value, chain.Receiver);
        if (receiver is not null) RequireReceiver(receiver, assignment.Position);
        var (probe, within, symbolInfo, diagnostics) = ProbeMember(assignment.Target.Name, receiver);
        var symbol = symbolInfo.Symbol ?? (symbolInfo.CandidateSymbols.Length == 1 ? symbolInfo.CandidateSymbols[0] : null);
        ITypeSymbol targetSymbolType;
        if (symbol is IFieldSymbol field)
        {
            if (field.IsStatic != (receiver is null)) throw Error($"Assign C# field '{assignment.Target.Name}' {(field.IsStatic ? "through its declaring type" : "through an instance; it must be static for assignment through a type")}.", "BCS1012");
            if (!probe.IsSymbolAccessibleWithin(field, within))
                throw Error($"Cannot assign C# field '{assignment.Target.Name}': member is not accessible.", "BCS1016");
            if (field.IsConst || field.IsReadOnly)
                throw Error($"C# field '{assignment.Target.Name}' is read-only or constant and cannot be assigned.", "BCS1014");
            targetSymbolType = field.Type;
        }
        else if (symbol is IPropertySymbol prop)
        {
            if (prop.IsStatic != (receiver is null)) throw Error($"Assign C# property '{assignment.Target.Name}' {(prop.IsStatic ? "through its declaring type" : "through an instance; it must be static for assignment through a type")}.", "BCS1012");
            if (prop.IsIndexer || !probe.IsSymbolAccessibleWithin(prop, within))
                throw Error($"Cannot assign C# property '{assignment.Target.Name}': member is not accessible.", "BCS1016");
            if (prop.SetMethod is null || prop.SetMethod.IsInitOnly || !probe.IsSymbolAccessibleWithin(prop.SetMethod, within))
                throw Error($"C# property '{assignment.Target.Name}' does not have an accessible setter.", "BCS1013");
            targetSymbolType = prop.Type;
        }
        else if (symbolInfo.CandidateSymbols.OfType<IFieldSymbol>().Any(f => !f.IsStatic)
            || symbolInfo.CandidateSymbols.OfType<IPropertySymbol>().Any(p => !p.IsStatic))
        {
            throw Error($"C# member '{assignment.Target.Name}' must be static to assign via CS::.", "BCS1012");
        }
        else
        {
            var detail = string.Join(" ", diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.GetMessage()));
            throw Error($"Cannot resolve writable C# field or property '{assignment.Target.Name}'. Expected an accessible mutable field or settable property. {detail}", "BCS1016");
        }
        var targetType = Map(targetSymbolType);
        if (targetType is null)
            throw Error($"C# member '{assignment.Target.Name}' has unsupported type '{targetSymbolType.ToDisplayString()}'; expected int, float, string, a BB.Types class or a supported C# reference.", "BCS1015");
        IrExpression converted;
        if (value.Type == targetType.Value)
            converted = value;
        else if (value.Type == ValueType.Null && targetType.Value.IsObject)
            converted = new IrObjectOperation("null", targetType.Value, null, "");
        else if (value.Type == ValueType.Integer && targetType.Value == ValueType.Float ||
            targetType.Value.IsManaged && value.Type.IsObject && HasReferenceConversion(value.Type, targetType.Value))
            converted = new IrConvert(value, targetType.Value);
        else
            throw Error($"C# assignment to '{assignment.Target.Name}' expects exact {targetType.Value} (or Integer-to-Float promotion); use Int, Float or Str explicitly.", "BCS1017");
        return new IrCSharpMemberAssign(assignment.Target.Name, converted, assignment.Position, receiver);
    }

    private (IrExpression Receiver, string LeafName)? SplitStaticChain(string qualifiedName, SourcePosition at)
    {
        var parts = qualifiedName.Split('.');
        if (parts.Length < 3) return null;
        // Walk from shortest prefix (Type.Member) so namespaces and nested types are skipped accurately.
        for (var i = 1; i < parts.Length - 1; i++)
        {
            var prefix = string.Join('.', parts[..(i + 1)]);
            var (_, _, symbolInfo, _) = ProbeMember(prefix, null);
            var symbol = symbolInfo.Symbol ?? (symbolInfo.CandidateSymbols.Length == 1 ? symbolInfo.CandidateSymbols[0] : null);
            if (symbol is INamespaceOrTypeSymbol) continue;
            if (symbol is IFieldSymbol or IPropertySymbol)
            {
                IrExpression receiver = BindMemberRead(new CSharpMemberAccess(prefix, at), null);
                for (var j = i + 1; j < parts.Length - 1; j++)
                    receiver = BindMemberRead(new CSharpMemberAccess(parts[j], at), receiver);
                return (receiver, parts[^1]);
            }
            if (symbol is IMethodSymbol || symbolInfo.CandidateSymbols.OfType<IMethodSymbol>().Any())
                throw new BasicDiagnosticException(at.File ?? sourcePath, at.Line, at.Column,
                    $"C# member '{prefix}' is a method; add '()' to call it via CS::.", "BCS1011");
            return null;
        }
        return null;
    }

    private static List<(string Name, ValueType Type)> CollectDims(IReadOnlyList<Statement> statements)
    {
        var result = new List<(string Name, ValueType Type)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(IReadOnlyList<Statement> body)
        {
            foreach (var statement in body)
            {
                switch (statement)
                {
                    case Dim dim:
                        var name = Primitive.Name(dim.Name);
                        if (seen.Add(name)) result.Add((name, Primitive.Type(dim.Name)));
                        break;
                    case If conditional:
                        Walk(conditional.Then);
                        Walk(conditional.Else);
                        break;
                    case While loop: Walk(loop.Body); break;
                    case Repeat loop: Walk(loop.Body); break;
                    case For loop: Walk(loop.Body); break;
                    case ForEach loop: Walk(loop.Body); break;
                    case Select selection:
                        foreach (var item in selection.Cases) Walk(item.Body);
                        Walk(selection.Default);
                        break;
                }
            }
        }
        Walk(statements);
        return result;
    }

    private static bool HasFixedVectors(IReadOnlyList<Statement> statements) =>
        statements.OfType<TypeDeclaration>().Any(t => t.Fields.Any(f => f.Bound is not null));

    private (CSharpCompilation Probe, INamedTypeSymbol Within, SymbolInfo SymbolInfo, System.Collections.Immutable.ImmutableArray<Diagnostic> Diagnostics) ProbeMember(string name, IrExpression? receiver)
    {
        var target = receiver is null ? $"global::{name}" : $"{DefaultArgument(receiver.Type)}.{name}";
        var (model, memberExpr) = ProbeExpression(target);
        var probe = (CSharpCompilation)model.Compilation;
        var within = model.GetEnclosingSymbol(memberExpr.SpanStart)!.ContainingType;
        var symbolInfo = model.GetSymbolInfo(memberExpr);
        return (probe, within, symbolInfo, model.GetDiagnostics(memberExpr.Span));
    }

    private static ValueType? MapReadable(ITypeSymbol type)
    {
        var result = Map(type);
        // Preserve the bridge's safe integral widening without accepting double/bool/object.
        if (type.SpecialType is SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char)
            result = ValueType.Integer;
        return result;
    }

    private static ValueType? Map(ITypeSymbol type) => type.SpecialType switch
    {
        SpecialType.System_Int32 => ValueType.Integer,
        SpecialType.System_Single => ValueType.Float,
        SpecialType.System_String => ValueType.String,
        // A BASIC Type instance: BB.Types.<name>.
        _ when type is INamedTypeSymbol { ContainingType: { Name: "Types", ContainingType: { Name: "BB", ContainingType: null } } } named
            && named.ContainingNamespace.IsGlobalNamespace => ValueType.Object(named.Name),
        _ when type.SpecialType == SpecialType.None &&
            type.TypeKind is TypeKind.Class or TypeKind.Interface or TypeKind.Delegate or TypeKind.Array =>
            ValueType.Managed(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)),
        _ => null
    };
}
