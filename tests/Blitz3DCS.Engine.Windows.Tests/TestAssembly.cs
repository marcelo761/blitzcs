using System.Runtime.CompilerServices;
using Blitz3DCS.Engine.Windows;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Blitz3DCS.Engine.Windows.Tests;

internal static class TestAssemblyInitializer
{
    // Like a Blitz3D debug build, the tests open Graphics3D mode 0 in a window instead of fullscreen.
    [ModuleInitializer]
    internal static void UseDebugGraphicsMode() => LegacyGraphics.DebugGraphicsMode = true;
}
