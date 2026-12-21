using Blitz3DCS.Engine.Windows;
using Xunit;

namespace Blitz3DCS.Engine.Windows.Tests;

[Collection("LegacyGraphics static state")]
public sealed class LegacyGraphicsPixelOperationsTests
{
    private sealed class TestPixelBuffer : LegacyGraphics.BufferState
    {
        private readonly byte[] _gpuPixels;

        public TestPixelBuffer(int width, int height)
        {
            Width = width;
            Height = height;
            _gpuPixels = new byte[checked(width * height * 4)];
        }

        public override bool IsBackBuffer => false;
        public override int Width { get; }
        public override int Height { get; }
        public override LegacyGraphics.TextureFrame? Frame => null;

        public int FullReads { get; private set; }
        public int FullUploads { get; private set; }
        public int SinglePixelReads { get; private set; }
        public int SinglePixelWrites { get; private set; }
        public int GpuCopies { get; private set; }

        public int GetGpuArgb(int x, int y)
        {
            var offset = (y * Width + x) * 4;
            return LegacyGraphics.RgbaToArgb(
                _gpuPixels[offset], _gpuPixels[offset + 1], _gpuPixels[offset + 2], _gpuPixels[offset + 3]);
        }

        public void SetGpuArgb(int x, int y, int argb)
        {
            var offset = (y * Width + x) * 4;
            _gpuPixels[offset] = (byte)(argb >> 16);
            _gpuPixels[offset + 1] = (byte)(argb >> 8);
            _gpuPixels[offset + 2] = (byte)argb;
            _gpuPixels[offset + 3] = (byte)((uint)argb >> 24);
        }

        public byte[] GetGpuRgba(int x, int y)
        {
            var offset = (y * Width + x) * 4;
            return [_gpuPixels[offset], _gpuPixels[offset + 1], _gpuPixels[offset + 2], _gpuPixels[offset + 3]];
        }

        protected override byte[] ReadPixels()
        {
            FullReads++;
            return (byte[])_gpuPixels.Clone();
        }

        protected override void UploadPixels(byte[] pixels)
        {
            FullUploads++;
            Buffer.BlockCopy(pixels, 0, _gpuPixels, 0, _gpuPixels.Length);
        }

        protected override int ReadPixelUnlocked(int x, int y)
        {
            SinglePixelReads++;
            return GetGpuArgb(x, y);
        }

        protected override void WritePixelUnlocked(int x, int y, ReadOnlySpan<byte> rgba)
        {
            SinglePixelWrites++;
            rgba.CopyTo(_gpuPixels.AsSpan((y * Width + x) * 4, 4));
        }

        protected override void CopyPixelUnlockedTo(LegacyGraphics.BufferState destination, int sourceX, int sourceY,
            int destinationX, int destinationY)
        {
            GpuCopies++;
            var target = (TestPixelBuffer)destination;
            var sourceOffset = (sourceY * Width + sourceX) * 4;
            var destinationOffset = (destinationY * target.Width + destinationX) * 4;
            _gpuPixels.AsSpan(sourceOffset, 4).CopyTo(target._gpuPixels.AsSpan(destinationOffset, 4));
        }
    }

    [Fact]
    public void Public_pixel_command_contracts_match_blitz3d_profile()
    {
        AssertContract(nameof(LegacyGraphics.ReadPixel), typeof(int), parameterCount: 3, optionalStart: 2);
        AssertContract(nameof(LegacyGraphics.WritePixel), typeof(void), parameterCount: 4, optionalStart: 3);
        AssertContract(nameof(LegacyGraphics.CopyPixel), typeof(void), parameterCount: 6, optionalStart: 5);
        AssertContract(nameof(LegacyGraphics.CopyPixelFast), typeof(void), parameterCount: 6, optionalStart: 5);

        static void AssertContract(string methodName, Type returnType, int parameterCount, int optionalStart)
        {
            var method = typeof(LegacyGraphics).GetMethod(methodName);
            Assert.NotNull(method);
            Assert.True(method.IsPublic && method.IsStatic);
            Assert.Equal(returnType, method.ReturnType);

            var parameters = method.GetParameters();
            Assert.Equal(parameterCount, parameters.Length);
            for (var index = 0; index < parameters.Length; index++)
            {
                Assert.Equal(typeof(int), parameters[index].ParameterType);
                if (index < optionalStart)
                {
                    Assert.False(parameters[index].IsOptional);
                }
                else
                {
                    Assert.True(parameters[index].IsOptional);
                    Assert.Equal(0, parameters[index].DefaultValue);
                }
            }
        }
    }

    [Fact]
    public void ReadPixel_and_WritePixel_unlocked_roundtrip_argb_and_clip_without_locking()
    {
        LegacyGraphics.ResetForTests();
        try
        {
            var primary = new TestPixelBuffer(4, 3);
            var secondary = new TestPixelBuffer(2, 2);
            var primaryHandle = LegacyGraphics.RegisterBufferForTesting(primary, select: true);
            var secondaryHandle = LegacyGraphics.RegisterBufferForTesting(secondary);

            const int highAlpha = unchecked((int)0x80402010);
            const int opaque = unchecked((int)0xFF123456);
            const int zeroAlpha = 0x00ABCDEF;

            LegacyGraphics.WritePixel(1, 2, highAlpha);
            LegacyGraphics.WritePixel(3, 0, opaque, primaryHandle);
            LegacyGraphics.WritePixel(0, 1, zeroAlpha, secondaryHandle);

            Assert.Equal(new byte[] { 0x40, 0x20, 0x10, 0x80 }, primary.GetGpuRgba(1, 2));
            Assert.Equal(new byte[] { 0x12, 0x34, 0x56, 0xFF }, primary.GetGpuRgba(3, 0));
            Assert.Equal(new byte[] { 0xAB, 0xCD, 0xEF, 0x00 }, secondary.GetGpuRgba(0, 1));
            Assert.Equal(2, primary.SinglePixelWrites);
            Assert.Equal(1, secondary.SinglePixelWrites);
            Assert.Equal(0, primary.FullReads);
            Assert.Equal(0, primary.FullUploads);
            Assert.Null(primary.LockedPixels);
            Assert.Null(secondary.LockedPixels);

            Assert.Equal(highAlpha, LegacyGraphics.ReadPixel(1, 2));
            Assert.Equal(opaque, LegacyGraphics.ReadPixel(3, 0, primaryHandle));
            Assert.Equal(zeroAlpha, LegacyGraphics.ReadPixel(0, 1, secondaryHandle));
            Assert.Equal(0, LegacyGraphics.ReadPixel(0, 0));
            Assert.Null(primary.LockedPixels);

            var readsBeforeClip = primary.SinglePixelReads;
            var writesBeforeClip = primary.SinglePixelWrites;
            Assert.Equal(0, LegacyGraphics.ReadPixel(-1, 0));
            Assert.Equal(0, LegacyGraphics.ReadPixel(0, -1));
            Assert.Equal(0, LegacyGraphics.ReadPixel(4, 0));
            Assert.Equal(0, LegacyGraphics.ReadPixel(0, 3));
            Assert.Equal(0, LegacyGraphics.ReadPixel(int.MinValue, int.MaxValue));

            LegacyGraphics.WritePixel(-1, 0, opaque);
            LegacyGraphics.WritePixel(0, -1, opaque);
            LegacyGraphics.WritePixel(4, 2, opaque);
            LegacyGraphics.WritePixel(1, 3, opaque);
            LegacyGraphics.WritePixel(int.MaxValue, int.MinValue, opaque);

            Assert.Equal(readsBeforeClip, primary.SinglePixelReads);
            Assert.Equal(writesBeforeClip, primary.SinglePixelWrites);
            Assert.Equal(highAlpha, primary.GetGpuArgb(1, 2));
        }
        finally
        {
            LegacyGraphics.ResetForTests();
        }
    }

    [Fact]
    public void ReadPixel_and_WritePixel_locked_use_locked_pixels_preserve_nested_locks_and_clip()
    {
        LegacyGraphics.ResetForTests();
        try
        {
            var buffer = new TestPixelBuffer(3, 3);
            const int initial = unchecked((int)0xFF112233);
            const int updated = unchecked((int)0x80AABBCC);
            const int fastWritten = unchecked((int)0x40556677);
            buffer.SetGpuArgb(1, 1, initial);
            var handle = LegacyGraphics.RegisterBufferForTesting(buffer, select: true);

            LegacyGraphics.LockBuffer();
            LegacyGraphics.LockBuffer(handle);
            Assert.Equal(1, buffer.FullReads);

            Assert.Equal(initial, LegacyGraphics.ReadPixel(1, 1));
            LegacyGraphics.WritePixel(1, 1, updated);
            LegacyGraphics.WritePixelFast(2, 0, fastWritten, handle);

            Assert.Equal(updated, LegacyGraphics.ReadPixel(1, 1));
            Assert.Equal(updated, LegacyGraphics.ReadPixelFast(1, 1));
            Assert.Equal(unchecked((int)0xFF000000), LegacyGraphics.ReadPixelFast(3, 3));
            LegacyGraphics.WritePixelFast(3, 3, unchecked((int)0xFFFFFFFF));
            Assert.Equal(fastWritten, LegacyGraphics.ReadPixel(2, 0, handle));
            Assert.Equal(0, LegacyGraphics.ReadPixel(-1, 1));
            Assert.Equal(0, LegacyGraphics.ReadPixel(3, 1));
            LegacyGraphics.WritePixel(-1, 0, unchecked((int)0xFFFFFFFF));
            LegacyGraphics.WritePixel(0, 3, unchecked((int)0xFFFFFFFF));

            Assert.Equal(1, buffer.FullReads);
            Assert.Equal(0, buffer.SinglePixelWrites);
            Assert.Equal(0, buffer.FullUploads);
            Assert.Equal(initial, buffer.GetGpuArgb(1, 1));

            LegacyGraphics.UnlockBuffer(handle);
            Assert.NotNull(buffer.LockedPixels);
            Assert.Equal(0, buffer.FullUploads);

            LegacyGraphics.UnlockBuffer();
            Assert.Null(buffer.LockedPixels);
            Assert.Equal(1, buffer.FullUploads);
            Assert.Equal(updated, buffer.GetGpuArgb(1, 1));
            Assert.Equal(fastWritten, buffer.GetGpuArgb(2, 0));
        }
        finally
        {
            LegacyGraphics.ResetForTests();
        }
    }

    [Fact]
    public void CopyPixel_handles_all_four_lock_combinations_and_preserves_argb()
    {
        LegacyGraphics.ResetForTests();
        try
        {
            var source = new TestPixelBuffer(4, 2);
            var destination = new TestPixelBuffer(4, 2);
            var sourceHandle = LegacyGraphics.RegisterBufferForTesting(source);
            var destinationHandle = LegacyGraphics.RegisterBufferForTesting(destination);

            const int unlockedToUnlocked = unchecked((int)0xFF102030);
            const int lockedToLocked = unchecked((int)0x80445566);
            const int lockedToUnlocked = 0x00778899;
            const int unlockedToLocked = unchecked((int)0xC0DDEEFF);

            // 1. Unlocked -> Unlocked uses GPU copy path.
            source.SetGpuArgb(0, 0, unlockedToUnlocked);
            LegacyGraphics.CopyPixel(0, 0, sourceHandle, 1, 0, destinationHandle);
            Assert.Equal(unlockedToUnlocked, destination.GetGpuArgb(1, 0));
            Assert.Equal(1, source.GpuCopies);
            Assert.Equal(0, source.SinglePixelReads);
            Assert.Equal(0, destination.SinglePixelWrites);

            // 2. Locked -> Locked copies directly between locked pixel arrays.
            LegacyGraphics.LockBuffer(sourceHandle);
            LegacyGraphics.LockBuffer(destinationHandle);
            LegacyGraphics.WritePixelFast(1, 0, lockedToLocked, sourceHandle);
            LegacyGraphics.CopyPixel(1, 0, sourceHandle, 2, 0, destinationHandle);
            Assert.Equal(lockedToLocked, LegacyGraphics.ReadPixelFast(2, 0, destinationHandle));
            Assert.Equal(0, destination.GetGpuArgb(2, 0));
            Assert.Equal(1, source.GpuCopies);
            Assert.Equal(0, destination.SinglePixelWrites);
            LegacyGraphics.UnlockBuffer(destinationHandle);
            Assert.Equal(lockedToLocked, destination.GetGpuArgb(2, 0));

            // 3. Locked -> Unlocked uploads one pixel from source's locked pixels.
            LegacyGraphics.WritePixelFast(2, 1, lockedToUnlocked, sourceHandle);
            LegacyGraphics.CopyPixel(2, 1, sourceHandle, 3, 1, destinationHandle);
            Assert.Equal(lockedToUnlocked, destination.GetGpuArgb(3, 1));
            Assert.Equal(1, destination.SinglePixelWrites);
            Assert.Equal(0, source.FullUploads);
            Assert.NotNull(source.LockedPixels);
            LegacyGraphics.UnlockBuffer(sourceHandle);

            // 4. Unlocked -> Locked reads unlocked source into locked destination.
            source.SetGpuArgb(3, 0, unlockedToLocked);
            LegacyGraphics.LockBuffer(destinationHandle);
            var sourceReadsBefore = source.SinglePixelReads;
            LegacyGraphics.CopyPixel(3, 0, sourceHandle, 0, 1, destinationHandle);
            Assert.Equal(sourceReadsBefore + 1, source.SinglePixelReads);
            Assert.Equal(unlockedToLocked, LegacyGraphics.ReadPixelFast(0, 1, destinationHandle));
            Assert.Equal(0, destination.GetGpuArgb(0, 1));
            Assert.Null(source.LockedPixels);
            LegacyGraphics.UnlockBuffer(destinationHandle);
            Assert.Equal(unlockedToLocked, destination.GetGpuArgb(0, 1));
        }
        finally
        {
            LegacyGraphics.ResetForTests();
        }
    }

    [Fact]
    public void CopyPixel_supports_same_buffer_selected_defaults_and_clips_both_endpoints()
    {
        LegacyGraphics.ResetForTests();
        try
        {
            var first = new TestPixelBuffer(3, 2);
            var second = new TestPixelBuffer(2, 2);
            var firstHandle = LegacyGraphics.RegisterBufferForTesting(first, select: true);
            var secondHandle = LegacyGraphics.RegisterBufferForTesting(second);

            const int p0 = unchecked((int)0xFFAA1122);
            const int p1 = unchecked((int)0x80BB3344);
            const int p2 = 0x00CC5566;
            first.SetGpuArgb(0, 0, p0);
            second.SetGpuArgb(1, 1, p1);

            // Same-buffer copy using 0 for sourceBuffer and omitted destinationBuffer (= 0).
            LegacyGraphics.CopyPixel(0, 0, 0, 2, 1);
            Assert.Equal(p0, first.GetGpuArgb(2, 1));
            // Self-pixel copy is a safe no-op.
            LegacyGraphics.CopyPixel(2, 1, firstHandle, 2, 1, firstHandle);
            Assert.Equal(p0, first.GetGpuArgb(2, 1));

            // Explicit source into default selected destination (= 0).
            LegacyGraphics.CopyPixel(1, 1, secondHandle, 1, 0);
            Assert.Equal(p1, first.GetGpuArgb(1, 0));

            // Default selected source (0) into explicit destination.
            LegacyGraphics.SetBuffer(firstHandle);
            LegacyGraphics.LockBuffer();
            LegacyGraphics.WritePixelFast(0, 1, p2);
            LegacyGraphics.CopyPixel(0, 1, 0, 1, 1);
            Assert.Equal(p2, LegacyGraphics.ReadPixelFast(1, 1));
            LegacyGraphics.CopyPixel(1, 1, 0, 0, 0, secondHandle);
            Assert.Equal(p2, second.GetGpuArgb(0, 0));
            LegacyGraphics.UnlockBuffer();
            Assert.Equal(p2, first.GetGpuArgb(1, 1));

            // Out-of-bounds source or destination clips silently without GPU work or mutation.
            var firstCopies = first.GpuCopies;
            var secondCopies = second.GpuCopies;
            var firstWrites = first.SinglePixelWrites;
            var secondWrites = second.SinglePixelWrites;

            LegacyGraphics.CopyPixel(-1, 0, firstHandle, 0, 0, secondHandle);
            LegacyGraphics.CopyPixel(3, 0, firstHandle, 0, 0, secondHandle);
            LegacyGraphics.CopyPixel(0, 2, firstHandle, 0, 0, secondHandle);
            LegacyGraphics.CopyPixel(0, 0, firstHandle, -1, 0, secondHandle);
            LegacyGraphics.CopyPixel(0, 0, firstHandle, 2, 0, secondHandle);
            LegacyGraphics.CopyPixel(0, 0, firstHandle, 0, 2, secondHandle);

            Assert.Equal(firstCopies, first.GpuCopies);
            Assert.Equal(secondCopies, second.GpuCopies);
            Assert.Equal(firstWrites, first.SinglePixelWrites);
            Assert.Equal(secondWrites, second.SinglePixelWrites);
            Assert.Equal(p2, second.GetGpuArgb(0, 0));
        }
        finally
        {
            LegacyGraphics.ResetForTests();
        }
    }

    [Fact]
    public void CopyPixelFast_copies_locked_pixels_and_validates_locks_and_bounds()
    {
        LegacyGraphics.ResetForTests();
        try
        {
            var source = new TestPixelBuffer(3, 2);
            var destination = new TestPixelBuffer(2, 3);
            var sourceHandle = LegacyGraphics.RegisterBufferForTesting(source);
            var destinationHandle = LegacyGraphics.RegisterBufferForTesting(destination, select: true);

            const int argbA = unchecked((int)0x80123456);
            const int argbB = 0x00FEDCBA;

            // Both unlocked -> rejected.
            Assert.Throws<InvalidOperationException>(() =>
                LegacyGraphics.CopyPixelFast(0, 0, sourceHandle, 0, 0, destinationHandle));

            // Source locked, destination unlocked -> rejected.
            LegacyGraphics.LockBuffer(sourceHandle);
            Assert.Throws<InvalidOperationException>(() =>
                LegacyGraphics.CopyPixelFast(0, 0, sourceHandle, 0, 0, destinationHandle));
            LegacyGraphics.UnlockBuffer(sourceHandle);

            // Source unlocked, destination locked -> rejected.
            LegacyGraphics.LockBuffer(destinationHandle);
            Assert.Throws<InvalidOperationException>(() =>
                LegacyGraphics.CopyPixelFast(0, 0, sourceHandle, 0, 0, destinationHandle));

            // Both locked -> copies directly with default destinationBuffer = 0 and explicit handles.
            LegacyGraphics.LockBuffer(sourceHandle);
            LegacyGraphics.WritePixelFast(2, 1, argbA, sourceHandle);
            LegacyGraphics.WritePixelFast(0, 0, argbB, sourceHandle);

            LegacyGraphics.CopyPixelFast(2, 1, sourceHandle, 1, 2);
            LegacyGraphics.CopyPixelFast(0, 0, sourceHandle, 0, 1, destinationHandle);
            Assert.Equal(argbA, LegacyGraphics.ReadPixelFast(1, 2));
            Assert.Equal(argbB, LegacyGraphics.ReadPixelFast(0, 1, destinationHandle));

            // Same-buffer copy using 0 for sourceBuffer and default destinationBuffer = 0.
            LegacyGraphics.CopyPixelFast(1, 2, 0, 0, 0);
            Assert.Equal(argbA, LegacyGraphics.ReadPixelFast(0, 0));
            LegacyGraphics.CopyPixelFast(0, 0, destinationHandle, 0, 0, destinationHandle);
            Assert.Equal(argbA, LegacyGraphics.ReadPixelFast(0, 0));

            Assert.Equal(0, source.GpuCopies);
            Assert.Equal(0, destination.GpuCopies);
            Assert.Equal(0, destination.SinglePixelWrites);
            Assert.Equal(0, destination.FullUploads);

            // Out-of-bounds coordinates throw instead of clipping.
            Assert.Throws<ArgumentOutOfRangeException>("sourceX", () =>
                LegacyGraphics.CopyPixelFast(-1, 0, sourceHandle, 0, 0, destinationHandle));
            Assert.Throws<ArgumentOutOfRangeException>("sourceX", () =>
                LegacyGraphics.CopyPixelFast(3, 0, sourceHandle, 0, 0, destinationHandle));
            Assert.Throws<ArgumentOutOfRangeException>("sourceY", () =>
                LegacyGraphics.CopyPixelFast(0, -1, sourceHandle, 0, 0, destinationHandle));
            Assert.Throws<ArgumentOutOfRangeException>("sourceY", () =>
                LegacyGraphics.CopyPixelFast(0, 2, sourceHandle, 0, 0, destinationHandle));
            Assert.Throws<ArgumentOutOfRangeException>("destinationX", () =>
                LegacyGraphics.CopyPixelFast(0, 0, sourceHandle, -1, 0, destinationHandle));
            Assert.Throws<ArgumentOutOfRangeException>("destinationX", () =>
                LegacyGraphics.CopyPixelFast(0, 0, sourceHandle, 2, 0, destinationHandle));
            Assert.Throws<ArgumentOutOfRangeException>("destinationY", () =>
                LegacyGraphics.CopyPixelFast(0, 0, sourceHandle, 0, -1, destinationHandle));
            Assert.Throws<ArgumentOutOfRangeException>("destinationY", () =>
                LegacyGraphics.CopyPixelFast(0, 0, sourceHandle, 0, 3, destinationHandle));

            LegacyGraphics.UnlockBuffer(sourceHandle);
            LegacyGraphics.UnlockBuffer(destinationHandle);
            Assert.Equal(argbA, destination.GetGpuArgb(1, 2));
            Assert.Equal(argbA, destination.GetGpuArgb(0, 0));
            Assert.Equal(argbB, destination.GetGpuArgb(0, 1));
        }
        finally
        {
            LegacyGraphics.ResetForTests();
        }
    }

    [Fact]
    public void Pixel_commands_reject_uninitialized_invalid_and_freed_buffers()
    {
        LegacyGraphics.ResetForTests();
        try
        {
            // No display started: default backbuffer commands fail even for out-of-bounds coordinates.
            Assert.Throws<InvalidOperationException>(() => _ = LegacyGraphics.ReadPixel(0, 0));
            Assert.Throws<InvalidOperationException>(() => _ = LegacyGraphics.ReadPixel(-1, -1));
            Assert.Throws<InvalidOperationException>(() => LegacyGraphics.WritePixel(0, 0, 0));
            Assert.Throws<InvalidOperationException>(() => LegacyGraphics.CopyPixel(0, 0, 0, 0, 0));
            Assert.Throws<InvalidOperationException>(() => LegacyGraphics.CopyPixelFast(0, 0, 0, 0, 0));

            // Invalid explicit handles fail before clipping.
            Assert.Throws<ArgumentException>(() => _ = LegacyGraphics.ReadPixel(-1, -1, 999));
            Assert.Throws<ArgumentException>(() => LegacyGraphics.WritePixel(-1, -1, 0, 999));

            var live = new TestPixelBuffer(2, 2);
            var doomed = new TestPixelBuffer(2, 2);
            var liveHandle = LegacyGraphics.RegisterBufferForTesting(live);
            var doomedHandle = LegacyGraphics.RegisterBufferForTesting(doomed);
            LegacyGraphics.UnregisterBufferForTesting(doomedHandle);

            Assert.Throws<ArgumentException>(() => _ = LegacyGraphics.ReadPixel(0, 0, doomedHandle));
            Assert.Throws<ArgumentException>(() => LegacyGraphics.WritePixel(0, 0, 0, doomedHandle));
            Assert.Throws<ArgumentException>(() => LegacyGraphics.CopyPixel(-1, -1, doomedHandle, 0, 0, liveHandle));
            Assert.Throws<ArgumentException>(() => LegacyGraphics.CopyPixel(-1, -1, liveHandle, 0, 0, doomedHandle));
            Assert.Throws<ArgumentException>(() => LegacyGraphics.CopyPixelFast(0, 0, doomedHandle, 0, 0, liveHandle));
            Assert.Throws<ArgumentException>(() => LegacyGraphics.CopyPixelFast(0, 0, liveHandle, 0, 0, doomedHandle));
        }
        finally
        {
            LegacyGraphics.ResetForTests();
        }
    }
}
