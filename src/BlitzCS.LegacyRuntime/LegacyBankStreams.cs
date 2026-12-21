namespace BlitzCS.LegacyRuntime;

/// <summary>Bounded byte-array transfers to and from legacy banks.</summary>
/// <remarks>Copies bytes across the bank boundary so callers never retain a bank span.</remarks>
public static class LegacyBankStreams
{
    public static int TransferLength(int bank, int offset, int requested) =>
        LegacyBanks.TransferLength(bank, offset, requested);

    public static byte[] ReadRange(int bank, int offset, int requested) =>
        LegacyBanks.ReadRange(bank, offset, requested);

    public static int WriteRange(int bank, int offset, byte[] source, int count) =>
        LegacyBanks.WriteRange(bank, offset, source, count);
}
