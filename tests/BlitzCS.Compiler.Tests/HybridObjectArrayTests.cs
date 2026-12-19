using BlitzCS.Compiler;
using Xunit;

namespace BlitzCS.Compiler.Tests;

/// <summary>BASIC Types and Dim arrays shared with embedded C# (docs/typed-interop.md, "Objetos e arrays").</summary>
public sealed class HybridObjectArrayTests
{
    private static object? Global(System.Reflection.Assembly assembly, string name) => assembly.GetType("BB")!.GetField(name.ToLowerInvariant())!.GetValue(null);

    [Fact]
    public void Csharp_creates_reads_and_deletes_basic_objects_through_cs_calls()
    {
        ArrayCompilerTests.WithAssembly("""
            Type Player
              Field name$
              Field score%
            End Type
            Global total%, nulls%, remaining%, count%, firstName$, handleMatches%
            <?cs module
            public static class Game
            {
                public static BB.Types.player Spawn(string name, int score)
                {
                    var player = BB.Types.player.New();
                    player.@name = name;
                    player.@score = score;
                    return player;
                }
                public static int Total() { var sum = 0; foreach (var player in BB.Types.player.Each()) sum += player.@score; return sum; }
                public static int IsNull(BB.Types.player player) => player is null ? 1 : 0;
                public static void Remove(BB.Types.player player) => BB.Types.player.Delete(player);
                public static int Handle(BB.Types.player player) => BB.Types.player.Handle(player);
            }
            ?>
            a.Player = CS::Game.Spawn("Ana", 40)
            b.Player = CS::Game.Spawn("Bia", 2)
            total = CS::Game.Total()
            nulls = CS::Game.IsNull(Null)
            handleMatches = CS::Game.Handle(a) = Handle(a)
            CS::Game.Remove(b)
            remaining = CS::Game.Total()
            For p.Player = Each Player
              count = count + 1
            Next
            f.Player = First Player
            firstName = f\name
            """, assembly =>
        {
            Assert.Equal(42, Global(assembly, "total"));
            Assert.Equal(1, Global(assembly, "nulls"));
            Assert.Equal(1, Global(assembly, "handleMatches"));
            Assert.Equal(40, Global(assembly, "remaining"));
            Assert.Equal(1, Global(assembly, "count"));
            Assert.Equal("Ana", Global(assembly, "firstName"));
        }, "hybrid-objects.bb");
    }

    [Fact]
    public void Embedded_csharp_reads_and_writes_dim_arrays_with_basic_bounds()
    {
        ArrayCompilerTests.WithAssembly("""
            Type Item
              Field value%
            End Type
            Dim grid%(2,3)
            Dim items.Item(1)
            Global result%, itemValue%
            grid(1,2) = 40
            <?cs
            BB.Arrays.@grid[1, 2] += 2;
            BB.@result = BB.Arrays.@grid[1, 2] * 100 + BB.Arrays.@grid.Rank * 10 + BB.Arrays.@grid.Length(1);
            BB.Arrays.@items[1] = BB.Types.item.New();
            BB.Arrays.@items[1].@value = 7;
            ?>
            itemValue = items(1)\value
            """, assembly =>
        {
            Assert.Equal(4224, Global(assembly, "result"));
            Assert.Equal(7, Global(assembly, "itemValue"));
        }, "hybrid-arrays.bb");
    }

    [Fact]
    public void Csharp_array_access_reports_basic_bounds_errors()
    {
        ArrayCompilerTests.WithAssembly("""
            Dim grid%(2)
            <?cs BB.Arrays.@grid[3] = 1; ?>
            """, _ => { }, "hybrid-bounds.bb", error =>
            Assert.Equal("C#: Array 'grid': index 3 on axis 1 is outside 0..2.", error.Message));
    }

    [Fact]
    public void Cs_calls_check_object_types_and_refuse_void_values()
    {
        const string types = """
            Type Player
              Field score%
            End Type
            Type Enemy
              Field score%
            End Type
            <?cs module
            public static class Game
            {
                public static int Score(BB.Types.player player) => player.@score;
                public static void Reset() { }
            }
            ?>

            """;
        var wrongType = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(types + "e.Enemy = New Enemy\nx = CS::Game.Score(e)", "hybrid-types.bb"));
        Assert.Contains("Cannot resolve C# static call 'Game.Score'", wrongType.Message);
        var voidValue = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(types + "x = CS::Game.Reset()", "hybrid-types.bb"));
        Assert.Equal(14, voidValue.Line);
        BasicCompiler.Compile(types + "CS::Game.Reset()", "hybrid-types.bb");
    }
}
