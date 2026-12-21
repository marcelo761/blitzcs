using System.Runtime.InteropServices;

namespace BlitzCS.LegacyRuntime;

/// <summary>Blitz3D CallDLL (bbbank.cpp:130, gxruntime.cpp:1200).</summary>
public static partial class LegacyBanks
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DllBankFunction(nint input, int inputSize, nint output, int outputSize);

    private static readonly Dictionary<string, nint> CallDllLibraries =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private static readonly Dictionary<(nint Library, string Function), DllBankFunction> CallDllFunctions = [];
    private static readonly object CallDllGate = new();

    /// <summary>
    /// Calls <c>int function(const void *in, int in_size, void *out, int out_size)</c> exported by a DLL of the
    /// process architecture. Libraries and functions are loaded once and cached; a missing library or export
    /// returns 0. Bank handle 0 passes a null pointer and a size of 0. Using one bank as both input and
    /// output passes the same pointer and size to both arguments.
    /// </summary>
    public static int CallDLL(string dllName, string functionName, int inBank = 0, int outBank = 0)
    {
        ArgumentNullException.ThrowIfNull(dllName);
        ArgumentNullException.ThrowIfNull(functionName);
        DllBankFunction function;
        lock (CallDllGate)
        {
            if (!CallDllLibraries.TryGetValue(dllName, out var library))
            {
                if (!NativeLibrary.TryLoad(dllName, out library)) return 0;
                CallDllLibraries.Add(dllName, library);
            }
            if (!CallDllFunctions.TryGetValue((library, functionName), out function!))
            {
                if (!NativeLibrary.TryGetExport(library, functionName, out var address)) return 0;
                function = Marshal.GetDelegateForFunctionPointer<DllBankFunction>(address);
                CallDllFunctions.Add((library, functionName), function);
            }
        }
        if (inBank == outBank)
            return WithBank(inBank, (pointer, size) => function(pointer, size, pointer, size));

        return WithBank(inBank, (input, inputSize) =>
            WithBank(outBank, (output, outputSize) => function(input, inputSize, output, outputSize)));
    }

    private static int WithBank(int bank, Func<nint, int, int> operation) =>
        bank == 0 ? operation(0, 0) : Store.WithFullPointer(bank, operation);
}
