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
    public void Csharp_references_keep_identity_and_dispatch_through_base_types_and_interfaces()
    {
        ArrayCompilerTests.WithAssembly("""
            Global initial$, dispatched$, tracked$, reused%, cleared%, calls%, concrete%, items%
            <?cs module
            namespace Game
            {
                public interface IActor { string Act(); }
                public abstract class Actor : IActor
                {
                    public int Power;
                    public string Name { get; set; }
                    public abstract string Act();
                    public Actor Self() => this;
                    public string Label<T>(T value, string separator = ":") => Name + separator + value;
                    public void Rename(string name) => Name = name;
                }
                public sealed class Player(int power) : Actor
                {
                    public override string Act() => "Player " + Power;
                    internal void Initialize() => Power = power;
                    public int StartingPower => power;
                }
                public static class Registry
                {
                    public static Actor Current { get; set; }
                    public static Actor Read() { BB.calls++; return Current; }
                    public static string Describe(IActor actor) => actor.Act();
                }
            }
            ?>
            Local player.CS::Game.Player = CS::New Game.Player(8)
            CS::(player).Initialize()
            Local actor.CS::Game.Actor = player
            Local iface.CS::Game.IActor = actor
            concrete = CS::Cast(Game.Player, iface).StartingPower
            Local list.CS::System.Collections.Generic.List<Game.Actor> = CS::New System.Collections.Generic.List<Game.Actor>()
            CS::(list).Add(player)
            items = CS::(list).Count
            initial = CS::(iface).Act()
            CS::(actor).Power = 42
            CS::(actor).Rename("Ana")
            dispatched = CS::Game.Registry.Describe(actor)
            CS::Game.Registry.Current = player
            CS::Game.Registry.Read().Self().Name = "Bia"
            tracked = CS::(actor).Label(7)
            reused = actor = player
            actor = Null
            cleared = actor = Null
            """, assembly =>
        {
            Assert.Equal(8, Global(assembly, "concrete"));
            Assert.Equal(1, Global(assembly, "items"));
            Assert.Equal("Player 8", Global(assembly, "initial"));
            Assert.Equal("Player 42", Global(assembly, "dispatched"));
            Assert.Equal("Bia:7", Global(assembly, "tracked"));
            Assert.Equal(1, Global(assembly, "reused"));
            Assert.Equal(1, Global(assembly, "cleared"));
            Assert.Equal(1, Global(assembly, "calls"));
        }, "hybrid-csharp-instances.bb");
    }

    [Theory]
    [InlineData("Local x.CS::Game.Parent = CS::New Game.Parent()", "Cannot resolve C# constructor")]
    [InlineData("Local x.CS::Game.Child = CS::New Game.Child(1)", "Cannot resolve C# constructor")]
    [InlineData("Local x.CS::Game.Child\nCS::(x).Value = 2", "accessible setter")]
    [InlineData("Local x.CS::Game.Child\nPrint CS::(x).Hidden()", "Cannot resolve C# instance call")]
    [InlineData("Local x.CS::Game.Parent\nLocal y.CS::Game.Child = x", "Cannot convert")]
    [InlineData("Print CS::(1).Value", "requires a C# reference")]
    public void Csharp_instance_binding_reports_errors_at_the_basic_source(string statement, string message)
    {
        const string module = """
            <?cs module
            namespace Game
            {
                public abstract class Parent { }
                public sealed class Child : Parent
                {
                    public int Value { get; private set; }
                    private int Hidden() => 7;
                }
            }
            ?>

            """;
        var error = Assert.Throws<BasicDiagnosticException>(() => BasicCompiler.Compile(module + statement, "bad-instance.bb"));
        Assert.Contains(message, error.Message);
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

    [Fact]
    public void Cs_members_read_and_write_static_fields_constants_properties_and_objects()
    {
        ArrayCompilerTests.WithAssembly("""
            Type Hero
              Field name$
              Field hp%
            End Type
            Global msg$, emptyStr$, vida%, speed#, constVal%, roVal%, wideByte%, wideShort%, wideChar%
            Global heroName$, heroAfterNull%, nsValue%, fnRead%, fnWrite%
            <?cs module
            namespace MyGame.Core
            {
                public static class Config
                {
                    public static int Bonus = 7;
                }
            }
            public static class State
            {
                public static string Message = "rebentado";
                public static string NullText = null;
                public static int Hp = 100;
                public static float Speed { get; set; } = 1.5f;
                public const int MaxHp = 250;
                public static readonly int ReadOnlyVal = 42;
                public static byte SmallByte = 12;
                public static short SmallShort = -34;
                public static char Letter = 'A';
                public static BB.Types.hero Current = null;
            }
            ?>
            msg = CS::State.Message
            emptyStr = CS::State.NullText
            CS::State.Hp = 80
            vida = CS::State.Hp
            CS::State.Speed = 3
            speed = CS::State.Speed
            constVal = CS::State.MaxHp
            roVal = CS::State.ReadOnlyVal
            wideByte = CS::State.SmallByte
            wideShort = CS::State.SmallShort
            wideChar = CS::State.Letter
            CS::State.Current = New Hero
            CS::State.Current\name = "Ana"
            heroName = CS::State.Current\name
            CS::State.Current = Null
            heroAfterNull = CS::State.Current = Null
            nsValue = CS::MyGame.Core.Config.Bonus
            Function UpdateFromBasic%()
              CS::MyGame.Core.Config.Bonus = 99
              Return CS::MyGame.Core.Config.Bonus
            End Function
            fnRead = UpdateFromBasic()
            fnWrite = CS::MyGame.Core.Config.Bonus
            """, assembly =>
        {
            Assert.Equal("rebentado", Global(assembly, "msg"));
            Assert.Equal("", Global(assembly, "emptyStr"));
            Assert.Equal(80, Global(assembly, "vida"));
            Assert.Equal(3f, Global(assembly, "speed"));
            Assert.Equal(250, Global(assembly, "constVal"));
            Assert.Equal(42, Global(assembly, "roVal"));
            Assert.Equal(12, Global(assembly, "wideByte"));
            Assert.Equal(-34, Global(assembly, "wideShort"));
            Assert.Equal((int)'A', Global(assembly, "wideChar"));
            Assert.Equal("Ana", Global(assembly, "heroName"));
            Assert.Equal(1, Global(assembly, "heroAfterNull"));
            Assert.Equal(7, Global(assembly, "nsValue"));
            Assert.Equal(99, Global(assembly, "fnRead"));
            Assert.Equal(99, Global(assembly, "fnWrite"));
        }, "hybrid-members.bb");
    }

    [Fact]
    public void Cs_members_reject_invalid_access_and_assignments()
    {
        const string module = """
            <?cs module
            public class Box
            {
                public const int Limit = 10;
                public static readonly int Fixed = 20;
                public static int GetOnly { get; } = 30;
                public static int PrivateSet { get; private set; } = 40;
                private static int _hidden;
                public static int WriteOnly { set { _hidden = value; } }
                public int InstanceField = 50;
                public int InstanceProp { get; set; } = 60;
                public static int Count = 1;
                public static double Unsupported = 2.5;
                public static bool Flag = true;
                public static object AnyObj = "x";
                public static int Ping() => 7;
            }
            ?>

            """;

        var writeConst = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "CS::Box.Limit = 5", "m.bb"));
        Assert.Contains("read-only or constant", writeConst.Message);

        var writeRo = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "CS::Box.Fixed = 5", "m.bb"));
        Assert.Contains("read-only or constant", writeRo.Message);

        var writeGetOnly = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "CS::Box.GetOnly = 5", "m.bb"));
        Assert.Contains("does not have an accessible setter", writeGetOnly.Message);

        var writePrivateSet = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "CS::Box.PrivateSet = 5", "m.bb"));
        Assert.Contains("does not have an accessible setter", writePrivateSet.Message);

        var readWriteOnly = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "x = CS::Box.WriteOnly", "m.bb"));
        Assert.Contains("does not have an accessible getter", readWriteOnly.Message);

        var readInstanceField = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "x = CS::Box.InstanceField", "m.bb"));
        Assert.Contains("must be static", readInstanceField.Message);

        var writeInstanceProp = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "CS::Box.InstanceProp = 1", "m.bb"));
        Assert.Contains("must be static", writeInstanceProp.Message);

        var methodNoParens = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "x = CS::Box.Ping", "m.bb"));
        Assert.Contains("add '()'", methodNoParens.Message);

        var wrongAssignType = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "CS::Box.Count = \"bad\"", "m.bb"));
        Assert.Contains("expects exact Integer", wrongAssignType.Message);

        var unsupportedDouble = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "x# = CS::Box.Unsupported", "m.bb"));
        Assert.Contains("unsupported type 'double'", unsupportedDouble.Message);

        var unsupportedBool = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "x = CS::Box.Flag", "m.bb"));
        Assert.Contains("unsupported type 'bool'", unsupportedBool.Message);

        var unsupportedObject = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "x$ = CS::Box.AnyObj", "m.bb"));
        Assert.Contains("unsupported type 'object'", unsupportedObject.Message);

        var constInit = Assert.Throws<BasicDiagnosticException>(() =>
            BasicCompiler.Compile(module + "Const X = CS::Box.Limit", "m.bb"));
        Assert.Contains("Const initializer cannot access C# members", constInit.Message);
    }
}
