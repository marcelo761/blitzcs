using Blitz3DCS.Graphics.D3D11;
using System.Numerics;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private const int BackBufferHandle = 1;
    // -1 is never a buffer: FastExt's SetBuffer_(-1) means "return the current buffer".
    private const int FirstTextureBufferHandle = -2;
    private const int TextureRenderTarget = 4096;
    private const int TextureDepthTarget = 8192;
    private const int TextureTargetFlags = TextureRenderTarget | TextureDepthTarget;
    private const int SphereMapTexture = 64;
    private const int CubeMapTexture = 128;
    // 512 (force high color) selects 16-bit storage on 1990s cards; textures here are always 32-bit.
    private static readonly Dictionary<int, TextureRep> Textures = [];
    private static readonly Dictionary<int, BufferTextureState> TextureBuffers = [];
    private static readonly Dictionary<int, BufferState> TestBuffers = [];
    private static int _nextTextureHandle = 1;
    private static int _nextTextureBufferHandle = FirstTextureBufferHandle;
    private static int _selectedBuffer = BackBufferHandle;

    internal static void BuildTextureMask(Span<byte> rgba)
    {
        for (var index = 0; index < rgba.Length; index += 4)
            rgba[index + 3] = (rgba[index] | rgba[index + 1] | rgba[index + 2]) == 0 ? (byte)0 : (byte)255;
    }

    /// <summary>
    /// Blitz3D's buildAlpha (ddutil.cpp): alpha becomes the average of the colour channels, and with
    /// <paramref name="whiten"/> the colour turns white.
    /// </summary>
    internal static void BuildTextureAlpha(Span<byte> rgba, bool whiten)
    {
        for (var index = 0; index < rgba.Length; index += 4)
        {
            rgba[index + 3] = (byte)((rgba[index] + rgba[index + 1] + rgba[index + 2]) / 3);
            if (whiten) rgba[index] = rgba[index + 1] = rgba[index + 2] = 255;
        }
    }

    /// <summary>
    /// ddUtil::loadSurface: the mask flag (4) keys black out; otherwise the alpha flag (2) builds alpha from colour for
    /// a source without alpha of its own, whitening it unless the colour flag (1) is set too.
    /// </summary>
    internal static void ApplyTextureAlphaFlags(DecodedImage image, int flags)
    {
        if ((flags & 4) != 0) BuildTextureMask(image.Rgba8);
        else if ((flags & 2) != 0 && !image.HasAlpha) BuildTextureAlpha(image.Rgba8, whiten: (flags & 1) == 0);
    }

    /// <summary>The decode cache key for how <see cref="ApplyTextureAlphaFlags"/> changes the pixels.</summary>
    private static int TextureAlphaMode(int flags) =>
        (flags & 4) != 0 ? 1 : (flags & 2) == 0 ? 0 : (flags & 1) != 0 ? 2 : 3;

    public static void ScaleTexture(int texture, float uScale, float vScale)
    {
        CheckThreadIfStarted();
        var rep = GetTexture(texture);
        rep.Scale = new Vector2(1 / uScale, 1 / vScale);
        rep.UpdateTransform();
    }

    public static void PositionTexture(int texture, float uPosition, float vPosition)
    {
        CheckThreadIfStarted();
        var rep = GetTexture(texture);
        rep.Position = new Vector2(-uPosition, -vPosition);
        rep.UpdateTransform();
    }

    public static void RotateTexture(int texture, float angle)
    {
        CheckThreadIfStarted();
        var rep = GetTexture(texture);
        rep.Rotation = -angle * (MathF.PI / 180);
        rep.UpdateTransform();
    }

    public static void TextureCoords(int texture, int coordinateSet)
    {
        CheckThreadIfStarted();
        if ((uint)coordinateSet > 1) throw new ArgumentOutOfRangeException(nameof(coordinateSet));
        GetTexture(texture).CoordinateSet = coordinateSet;
    }

    /// <summary>
    /// Decodes a texture file to RGBA8 with the colour key (flag 4) or alpha from colour (flag 2) applied. The returned buffer may be shared with
    /// other loads of the same unchanged file and must be treated as read-only.
    /// </summary>
    internal static DecodedImage PrepareTexturePixels(string file, int flags)
    {
        var path = Blitz3DCS.Runtime.LegacyFiles.AssetPath(file);
        var alphaMode = TextureAlphaMode(flags);
        string? fullPath = null;
        long ticks = 0, length = 0;
        try
        {
            var info = new FileInfo(path);
            if (info.Exists)
            {
                fullPath = info.FullName;
                ticks = info.LastWriteTimeUtc.Ticks;
                length = info.Length;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        if (fullPath is not null && TextureDecodeCache.TryGet(fullPath, ticks, length, alphaMode, out var w, out var h, out var cached))
            return new DecodedImage(w, h, cached);

        DecodedImage image;
        using (var stream = File.OpenRead(path))
            image = DecodeImage(stream);
        ApplyTextureAlphaFlags(image, flags);
        if (fullPath is not null)
            TextureDecodeCache.Add(fullPath, ticks, length, alphaMode, image.Width, image.Height, image.Rgba8);
        return image;
    }

    private static readonly Blitz3DCS.Engine.TextureFilters Filters = new();
    public static void TextureFilter(string match, int flags = 0) => Filters.Add(match, flags);
    public static void ClearTextureFilters() => Filters.Clear();

    private static int LoadTextureCore(string file, int flags)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        flags = Filters.Apply(file, flags);
        flags = NormalizeTextureFlags(flags);
        CheckThreadIfStarted();
        DecodedImage image;
        try
        {
            image = PrepareTexturePixels(file, flags);
        }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
        catch (ArgumentException) { return 0; }
        catch (InvalidOperationException) { return 0; }

        if ((flags & CubeMapTexture) != 0) return LoadCubeTexture(file, flags, image);
        var texture = CreateTexture(image.Width, image.Height, flags);
        GetTexture(texture).SourceName = file;
        try
        {
            RequireRenderer().UpdateTexturePixels(GetTexture(texture).Frames[0].Resource,
                0, 0, image.Width, image.Height, image.Rgba8);
            return texture;
        }
        catch
        {
            FreeTexture(texture);
            throw;
        }
    }

    /// <summary>
    /// A cube map file holds its six faces side by side, left to right in face order (cachedtexture.cpp:58-70);
    /// an image whose width is not a multiple of six loads nothing.
    /// </summary>
    private static int LoadCubeTexture(string file, int flags, DecodedImage image)
    {
        var faceWidth = image.Width / 6;
        if (faceWidth == 0 || faceWidth * 6 != image.Width) return 0;
        var texture = CreateTexture(faceWidth, image.Height, flags);
        var rep = GetTexture(texture);
        rep.SourceName = file;
        try
        {
            var cube = rep.Frames[0].SampledResource;
            var face = new byte[checked(faceWidth * image.Height * 4)];
            for (var index = 0; index < 6; index++)
            {
                for (var row = 0; row < image.Height; row++)
                    image.Rgba8.AsSpan(checked((row * image.Width + index * faceWidth) * 4), faceWidth * 4)
                        .CopyTo(face.AsSpan(row * faceWidth * 4));
                RequireRenderer().UpdateTexturePixels(cube.CubeFace(index), 0, 0, faceWidth, image.Height, face);
            }
            return texture;
        }
        catch
        {
            FreeTexture(texture);
            throw;
        }
    }

    /// <summary>Selects the face of a cube map that TextureBuffer and buffer commands work on.</summary>
    public static void SetCubeFace(int texture, int face)
    {
        CheckThreadIfStarted();
        var rep = GetTexture(texture);
        if ((uint)face > 5) throw new ArgumentOutOfRangeException(nameof(face), "Cube faces are numbered 0 to 5.");
        if ((rep.Flags & CubeMapTexture) == 0) return;
        rep.Frames[0].CubeFace = face;
    }

    /// <summary>Selects reflection (1), normal (2) or position (3) lookup, plus 4 for camera space.</summary>
    public static void SetCubeMode(int texture, int mode)
    {
        CheckThreadIfStarted();
        GetTexture(texture).CubeMode = mode;
    }

    /// <summary>Loads a row-major set of fixed-size frames from a texture image.</summary>
    public static int LoadAnimTexture(string file, int flags, int width, int height, int first, int count)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        flags = Filters.Apply(file, flags);
        flags = NormalizeTextureFlags(flags);
        CheckThreadIfStarted();

        // Blitz3D treats invalid animation geometry as a request for the whole image.
        if (width <= 0 || height <= 0 || first < 0 || count <= 0)
            return LoadTexture(file, flags);

        DecodedImage image;
        try
        {
            using var stream = File.OpenRead(Blitz3DCS.Runtime.LegacyFiles.AssetPath(file));
            image = DecodeImage(stream);
        }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
        catch (ArgumentException) { return 0; }
        catch (InvalidOperationException) { return 0; }

        ApplyTextureAlphaFlags(image, flags);
        var frames = SliceTextureFrames(image.Rgba8, image.Width, image.Height, width, height, first, count);
        if (frames is null) return 0;

        var texture = CreateTexture(width, height, flags, frames.Length);
        GetTexture(texture).SourceName = file;
        try
        {
            var renderer = RequireRenderer();
            for (var frame = 0; frame < frames.Length; frame++)
                renderer.UpdateTexturePixels(GetTexture(texture).Frames[frame].Resource,
                    0, 0, width, height, frames[frame]);
            return texture;
        }
        catch
        {
            FreeTexture(texture);
            throw;
        }
    }

    internal static byte[][]? SliceTextureFrames(ReadOnlySpan<byte> rgba, int imageWidth, int imageHeight,
        int frameWidth, int frameHeight, int first, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(imageWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(imageHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameHeight);
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var expectedBytes = checked(checked(imageWidth * imageHeight) * 4);
        if (rgba.Length != expectedBytes)
            throw new ArgumentException("Source pixel dimensions do not match the RGBA buffer.", nameof(rgba));

        var columns = imageWidth / frameWidth;
        var rows = imageHeight / frameHeight;
        var available = checked(columns * rows);
        if ((long)first + count > available) return null;

        var frameBytes = checked(checked(frameWidth * frameHeight) * 4);
        var frames = new byte[count][];
        for (var frame = 0; frame < count; frame++)
        {
            var index = first + frame;
            var originX = (index % columns) * frameWidth;
            var originY = (index / columns) * frameHeight;
            var pixels = new byte[frameBytes];
            for (var row = 0; row < frameHeight; row++)
            {
                var sourceOffset = ((originY + row) * imageWidth + originX) * 4;
                rgba.Slice(sourceOffset, frameWidth * 4).CopyTo(pixels.AsSpan(row * frameWidth * 4));
            }
            frames[frame] = pixels;
        }
        return frames;
    }

    /// <summary>Creates a procedural texture with one or more frames.</summary>
    private static int CreateTextureCore(int width, int height, int flags, int frames)
    {
        CheckThreadIfStarted();
        flags = NormalizeTextureFlags(flags);
        if ((flags & 4) != 0) flags |= 1 | 2;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
        _ = checked(checked(width * height) * 4 * frames);

        var renderer = RequireRenderer();
        var textureHandle = _nextTextureHandle;
        var nextTextureHandle = checked(textureHandle + 1);
        var framesToCreate = new List<TextureFrame>(frames);
        var addedBuffers = new List<int>(frames);
        try
        {
            for (var frameIndex = 0; frameIndex < frames; frameIndex++)
            {
                var cube = (flags & CubeMapTexture) != 0;
                var gpu = cube
                    ? renderer.CreateCubeTexture(width, height)
                    : renderer.CreateMutableTexture(width, height, mipmaps: (flags & 8) != 0,
                        depth: (flags & TextureDepthTarget) != 0);
                var bufferHandle = _nextTextureBufferHandle;
                _nextTextureBufferHandle = checked(bufferHandle - 1);
                var frame = new TextureFrame(gpu, bufferHandle);
                frame.Index = frameIndex;
                framesToCreate.Add(frame);
                // Alpha textures begin transparent; opaque textures begin black.
                if (cube)
                {
                    for (var face = 0; face < 6; face++)
                        renderer.ClearTexture(gpu.CubeFace(face), 0, 0, 0, (flags & 2) != 0 ? 0 : 1, clearColor: true, clearDepth: false);
                    // cachedtexture.cpp leaves a new cube map on face 1, the front.
                    frame.CubeFace = 1;
                }
                else
                    renderer.ClearTexture(gpu, 0, 0, 0, (flags & 2) != 0 ? 0 : 1, clearColor: true, clearDepth: (flags & TextureDepthTarget) != 0);
                addedBuffers.Add(bufferHandle);
            }

            var rep = new TextureRep(textureHandle, width, height, flags, framesToCreate);
            for (var frameIndex = 0; frameIndex < frames; frameIndex++)
            {
                var frame = framesToCreate[frameIndex];
                TextureBuffers.Add(frame.BufferHandle, new BufferTextureState(frame.BufferHandle, rep, frameIndex, frame));
            }
            Textures.Add(textureHandle, rep);
            _nextTextureHandle = nextTextureHandle;
            return textureHandle;
        }
        catch
        {
            foreach (var handle in addedBuffers) TextureBuffers.Remove(handle);
            foreach (var frame in framesToCreate) frame.SampledResource.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Original bbFreeTexture: <c>if( !t ) return; debugTexture(t); if( texture_set.erase( t ) ) delete t;</c>.
    /// 0 always returns; <c>debugTexture</c> ("Texture does not exist") only fires with the debug flag, so in a release
    /// build a never-valid or already-freed handle is a silent no-op (the erase fails and nothing is deleted).
    /// <c>delete t</c> only drops this handle's reference: the canvas lives on while a brush still holds the texture,
    /// and when it does die <c>~gxCanvas</c> ends an outstanding lock instead of failing
    /// (<c>if( locked_cnt ) surf-&gt;Unlock( 0 )</c>).
    /// </summary>
    public static void FreeTexture(int texture)
    {
        CheckThreadIfStarted();
        if (!Textures.Remove(texture, out var rep)) return;
        rep.ReleaseCallerHandle();
        DisposeIfUnreferenced(rep);
    }

    /// <summary>Returns the source filename associated with a loaded texture.</summary>
    public static string TextureName(int texture)
    {
        CheckThreadIfStarted();
        return GetTexture(texture).SourceName;
    }

    /// <summary>Returns a caller-owned handle aliasing one of a brush's texture stages.</summary>
    public static int GetBrushTexture(int brush, int index = 0)
    {
        CheckThreadIfStarted();
        if ((uint)index >= 8) throw new ArgumentOutOfRangeException(nameof(index));
        var binding = GetBrush(brush).Textures[index];
        var handle = _nextTextureHandle;
        var nextHandle = checked(handle + 1);
        // The original returns an owned Texture even when the brush stage has no canvas.
        var rep = binding?.Rep ?? new TextureRep(handle, 0, 0, 0, []);
        ObjectDisposedException.ThrowIf(rep.Disposed, rep);
        if (binding is not null) rep.RetainCallerHandle();
        try
        {
            Textures.Add(handle, rep);
            _nextTextureHandle = nextHandle;
            return handle;
        }
        catch
        {
            if (binding is not null) rep.ReleaseCallerHandle();
            throw;
        }
    }

    public static int TextureWidth(int texture)
    {
        CheckThreadIfStarted();
        return GetTexture(texture).Width;
    }

    public static int TextureHeight(int texture)
    {
        CheckThreadIfStarted();
        return GetTexture(texture).Height;
    }

    /// <summary>Gets the drawing-buffer handle for a zero-based texture frame.</summary>
    public static int TextureBuffer(int texture, int frame = 0)
    {
        CheckThreadIfStarted();
        var rep = GetTexture(texture);
        return (uint)frame < (uint)rep.Frames.Count ? rep.Frames[frame].BufferHandle : 0;
    }

    public static void TextureBlend(int texture, int blend)
    {
        CheckThreadIfStarted();
        // gxScene::setTexState has no default case: another value keeps the stage's previous color operation.
        GetTexture(texture).Blend = blend;
    }

    /// <summary>
    /// Sets one element of the matrix used by blend mode 6 to perturb the next texture stage's UVs.
    /// </summary>
    public static void TextureBumpEnvMat(int texture, int x, int y, float value)
    {
        CheckThreadIfStarted();
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(x, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(y, 1);
        if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value), "Bump environment values must be finite.");
        GetTexture(texture).BumpEnvMat[x, y] = value;
    }

    /// <summary>Stores the texture's bump-environment luminance scale (consumed only by blend mode 6).</summary>
    public static void TextureBumpEnvScale(int texture, float scale)
    {
        CheckThreadIfStarted();
        if (!float.IsFinite(scale)) throw new ArgumentOutOfRangeException(nameof(scale), "Bump environment scale must be finite.");
        GetTexture(texture).BumpEnvScale = scale;
    }

    /// <summary>Stores the texture's bump-environment luminance offset (consumed only by blend mode 6).</summary>
    public static void TextureBumpEnvOffset(int texture, float offset)
    {
        CheckThreadIfStarted();
        if (!float.IsFinite(offset)) throw new ArgumentOutOfRangeException(nameof(offset), "Bump environment offset must be finite.");
        GetTexture(texture).BumpEnvOffset = offset;
    }

    public static int BackBuffer()
    {
        CheckThreadIfStarted();
        EnsureImplicitGraphicsIfWindows();
        _ = RequireRenderer();
        return BackBufferHandle;
    }


    /// <summary>Returns the handle currently selected by SetBuffer.</summary>
    public static int GraphicsBuffer()
    {
        CheckThreadIfStarted();
        return _renderer is null ? 0 : _selectedBuffer;
    }

    public static void SetBuffer(int buffer)
    {
        CheckThreadIfStarted();
        // Original bbSetBuffer only switches the current canvas; it never checks or changes lock state.
        _ = GetBuffer(buffer);
        _selectedBuffer = buffer;
    }

    public static void LockBuffer(int buffer = 0)
    {
        CheckThreadIfStarted();
        GetBuffer(ResolveBufferHandle(buffer)).Lock();
    }

    public static void UnlockBuffer(int buffer = 0)
    {
        CheckThreadIfStarted();
        GetBuffer(ResolveBufferHandle(buffer)).Unlock();
    }

    /// <summary>Reads one clipped ARGB pixel from a locked or unlocked buffer, returning 0 outside the buffer.</summary>
    public static int ReadPixel(int x, int y, int buffer = 0)
    {
        CheckThreadIfStarted();
        var target = GetBuffer(ResolveBufferHandle(buffer));
        if (!InBounds(target, x, y)) return 0;
        if (target.LockedPixels is { } pixels)
            return ReadArgb(pixels, PixelOffset(target, x, y));
        return target.ReadUnlockedPixel(x, y);
    }

    /// <summary>Writes one clipped ARGB pixel to a locked or unlocked buffer, ignoring coordinates outside the buffer.</summary>
    public static void WritePixel(int x, int y, int argb, int buffer = 0)
    {
        CheckThreadIfStarted();
        var target = GetBuffer(ResolveBufferHandle(buffer));
        if (!InBounds(target, x, y)) return;
        if (target.LockedPixels is { } pixels)
        {
            WriteArgb(pixels, PixelOffset(target, x, y), argb);
            return;
        }
        Span<byte> rgba = stackalloc byte[4];
        WriteArgb(rgba, 0, argb);
        target.WriteUnlockedPixel(x, y, rgba);
    }

    public static void WritePixelFast(int x, int y, int argb, int buffer = 0)
    {
        CheckThreadIfStarted();
        var target = GetBuffer(ResolveBufferHandle(buffer));
        var pixels = target.LockedPixels ?? throw new InvalidOperationException("WritePixelFast requires the target buffer to be locked.");
        if (!InBounds(target, x, y)) return;
        WriteArgb(pixels, PixelOffset(target, x, y), argb);
    }

    public static int ReadPixelFast(int x, int y, int buffer = 0)
    {
        CheckThreadIfStarted();
        var target = GetBuffer(ResolveBufferHandle(buffer));
        var pixels = target.LockedPixels ?? throw new InvalidOperationException("ReadPixelFast requires the target buffer to be locked.");
        if (!InBounds(target, x, y)) return unchecked((int)0xFF000000);
        return ReadArgb(pixels, PixelOffset(target, x, y));
    }

    /// <summary>Copies one clipped pixel between locked or unlocked buffers.</summary>
    public static void CopyPixel(int sourceX, int sourceY, int sourceBuffer,
        int destinationX, int destinationY, int destinationBuffer = 0)
    {
        CheckThreadIfStarted();
        var source = GetBuffer(ResolveBufferHandle(sourceBuffer));
        var destination = GetBuffer(ResolveBufferHandle(destinationBuffer));
        if (!InBounds(source, sourceX, sourceY) || !InBounds(destination, destinationX, destinationY)) return;

        if (source.LockedPixels is { } sourcePixels)
        {
            var sourceOffset = PixelOffset(source, sourceX, sourceY, nameof(sourceX), nameof(sourceY));
            if (destination.LockedPixels is { } destinationPixels)
                CopyPixelBytes(sourcePixels, sourceOffset, destinationPixels,
                    PixelOffset(destination, destinationX, destinationY, nameof(destinationX), nameof(destinationY)));
            else
                destination.WriteUnlockedPixel(destinationX, destinationY, sourcePixels.AsSpan(sourceOffset, 4));
            return;
        }

        if (destination.LockedPixels is { } lockedDestination)
        {
            var argb = source.ReadUnlockedPixel(sourceX, sourceY);
            WriteArgb(lockedDestination,
                PixelOffset(destination, destinationX, destinationY, nameof(destinationX), nameof(destinationY)), argb);
            return;
        }

        source.CopyUnlockedPixelTo(destination, sourceX, sourceY, destinationX, destinationY);
    }

    /// <summary>Copies one pixel directly between two locked buffers.</summary>
    public static void CopyPixelFast(int sourceX, int sourceY, int sourceBuffer,
        int destinationX, int destinationY, int destinationBuffer = 0)
    {
        CheckThreadIfStarted();
        var source = GetBuffer(ResolveBufferHandle(sourceBuffer));
        var destination = GetBuffer(ResolveBufferHandle(destinationBuffer));
        var sourcePixels = source.LockedPixels ?? throw new InvalidOperationException("CopyPixelFast requires the source buffer to be locked.");
        var destinationPixels = destination.LockedPixels ?? throw new InvalidOperationException("CopyPixelFast requires the destination buffer to be locked.");
        var sourceOffset = PixelOffset(source, sourceX, sourceY, nameof(sourceX), nameof(sourceY));
        var destinationOffset = PixelOffset(destination, destinationX, destinationY, nameof(destinationX), nameof(destinationY));
        CopyPixelBytes(sourcePixels, sourceOffset, destinationPixels, destinationOffset);
    }

    /// <summary>Copies a clipped rectangle between the selected buffer and explicit texture buffers.</summary>
    public static void CopyRect(int sourceX, int sourceY, int width, int height, int destinationX, int destinationY,
        int sourceBuffer = 0, int destinationBuffer = 0)
    {
        var profileStart = EngineProfile.Enabled ? EngineProfile.Now() : 0;
        try { CopyRectImpl(sourceX, sourceY, width, height, destinationX, destinationY, sourceBuffer, destinationBuffer); }
        finally { if (EngineProfile.Enabled) EngineProfile.Add(EngineProfile.Copy, profileStart); }
    }

    private static void CopyRectImpl(int sourceX, int sourceY, int width, int height, int destinationX, int destinationY,
        int sourceBuffer, int destinationBuffer)
    {
        CheckThreadIfStarted();
        var renderer = RequireRenderer();
        var source = GetBuffer(ResolveBufferHandle(sourceBuffer));
        var destination = GetBuffer(ResolveBufferHandle(destinationBuffer));
        var clipped = ClipCopy(sourceX, sourceY, width, height, destinationX, destinationY,
            source.Width, source.Height, destination.Width, destination.Height);
        if (clipped.Width == 0 || clipped.Height == 0) return;

        if (source.LockedPixels is null && destination.LockedPixels is null)
        {
            renderer.CopyTextureRegion(source.IsBackBuffer ? null : source.Frame!.Resource,
                destination.IsBackBuffer ? null : destination.Frame!.Resource,
                clipped.SourceX, clipped.SourceY, clipped.DestinationX, clipped.DestinationY, clipped.Width, clipped.Height);
            ShowIfFrontBuffer(destination);
            return;
        }

        var sourcePixels = source.LockedPixels ?? (source.IsBackBuffer
            ? renderer.ReadTexturePixels()
            : renderer.ReadTexturePixels(source.Frame!.Resource));
        var copiedPixels = CopyPixels(sourcePixels, source.Width, clipped);
        if (destination.LockedPixels is { } destinationPixels)
            PastePixels(copiedPixels, destinationPixels, destination.Width, clipped);
        else
        {
            renderer.UpdateTexturePixels(destination.IsBackBuffer ? null : destination.Frame!.Resource,
                clipped.DestinationX, clipped.DestinationY, clipped.Width, clipped.Height, copiedPixels);
            ShowIfFrontBuffer(destination);
        }
    }

    /// <summary>Clears the selected texture buffer or the D3D11 backbuffer.</summary>
    internal static void ClearSelectedBuffer(float red, float green, float blue, bool clearColor = true, bool clearDepth = true)
    {
        CheckThreadIfStarted();
        if (!clearColor && !clearDepth) return;
        var target = GetBuffer(_selectedBuffer);
        if (target.LockedPixels is not null) return;
        if (clearColor && target.HasViewport && !ViewportCoversBuffer(target))
        {
            // gxCanvas::cls fills only the canvas viewport.
            ClearViewportColor(target, red, green, blue);
            clearColor = false;
            if (!clearDepth)
            {
                ShowIfFrontBuffer(target);
                return;
            }
        }
        if (target.IsBackBuffer)
            RequireRenderer().Clear(red, green, blue, clearColor, clearDepth);
        else
            RequireRenderer().ClearTexture(target.Frame!.Resource, red, green, blue, 1, clearColor, clearDepth);
        ShowIfFrontBuffer(target);
    }

    /// <summary>Acquires an immutable material view of a texture frame.</summary>
    internal static TextureBinding AcquireTextureBinding(int texture, int frame = 0)
    {
        CheckThreadIfStarted();
        var rep = GetTexture(texture);
        var selectedFrame = rep.Frames[ValidateFrame(rep, frame)];
        checked { rep.BindingReferences++; }
        return new TextureBinding(rep, selectedFrame);
    }

    internal static void ReleaseTextureBinding(TextureBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        binding.Dispose();
    }

    /// <summary>Releases all caller-owned textures before the renderer itself is disposed.</summary>
    internal static void CloseTextureBuffers()
    {
        CheckThreadIfStarted();
        foreach (var rep in Textures.Values.ToArray())
        {
            rep.CallerHandles = 0;
            DisposeIfUnreferenced(rep);
        }
        Filters.Reset();
        Textures.Clear();
        BackBufferState.Instance.DiscardLock();
        FrontBufferState.Instance.DiscardLock();
        foreach (var buffer in TestBuffers.Values) buffer.DiscardLock();
        TestBuffers.Clear();
        _selectedBuffer = BackBufferHandle;
        // Any outstanding binding has already been released by the graphics material owner.
        foreach (var rep in TextureBuffers.Values.Select(buffer => buffer.Rep).Distinct().ToArray())
        {
            foreach (var frame in rep.Frames) frame.SampledResource.Dispose();
            rep.Disposed = true;
        }
        TextureBuffers.Clear();
        _nextTextureHandle = 1;
        _nextTextureBufferHandle = FirstTextureBufferHandle;
    }

    /// <summary>
    /// Rejects a drawing-pipeline operation whose destination is itself locked. The original runtime has no
    /// global lock state: LockBuffer is a per-canvas lock count (gxcanvas.cpp lock/unlock), SetBuffer just
    /// switches the current canvas (bbgraphics.cpp bbSetBuffer), and Blt-based drawing only fails on the
    /// locked surface itself. Operations on any other buffer proceed while it is locked.
    /// </summary>
    private static void EnsureBufferUnlocked(BufferState buffer)
    {
        if (buffer.LockedPixels is not null)
            throw new InvalidOperationException("Only pixel read/write/copy operations are allowed while the target buffer is locked.");
    }

    /// <summary>
    /// The source canvas draws rectangles, ovals, text, images and Cls with DirectDraw Blt, which fails on a locked
    /// surface; Blitz3D ignores the failure, so those commands draw nothing while the buffer is locked.
    /// </summary>
    private static bool SelectedBufferIsLocked => GetBuffer(_selectedBuffer).LockedPixels is not null;

    /// <summary>gxCanvas::line's Bresenham walk from the first point to the second, both inclusive.</summary>
    internal static IEnumerable<(int X, int Y)> BresenhamPoints(int x0, int y0, int x1, int y1)
    {
        int dx = x1 - x0, dy = y1 - y0;
        if ((dx | dy) == 0) { yield return (x0, y0); yield break; }
        int sx = dx >= 0 ? 1 : -1, ax = Math.Abs(dx), sy = dy >= 0 ? 1 : -1, ay = Math.Abs(dy);
        if (ax > ay)
        {
            int ddf = -ax, sadj = ax + ax, padj = ay + ay;
            while (ax-- >= 0)
            {
                yield return (x0, y0);
                x0 += sx; ddf += padj; if (ddf >= 0) { y0 += sy; ddf -= sadj; }
            }
        }
        else
        {
            int ddf = -ay, sadj = ay + ay, padj = ax + ax;
            while (ay-- >= 0)
            {
                yield return (x0, y0);
                y0 += sy; ddf += padj; if (ddf >= 0) { x0 += sx; ddf -= sadj; }
            }
        }
    }

    /// <summary>Rejects an operation that replaces or releases a texture while any of its frame buffers is locked.</summary>
    private static void EnsureTextureUnlocked(TextureRep rep)
    {
        foreach (var buffer in TextureBuffers.Values)
            if (ReferenceEquals(buffer.Rep, rep)) EnsureBufferUnlocked(buffer);
    }

    internal static int NormalizeTextureFlags(int flags) =>
        // Blitz3D hands the flags to the driver unchecked, so bits it does not define are ignored. A negative mask
        // sets every Blitz3D bit; it must not also select the FastExt render target bits, which Blitz3D lacks.
        flags < 0 ? flags & 0x3ff : flags;

    internal static byte[] ArgbToRgbaPixels(ReadOnlySpan<int> argb)
    {
        var rgba = new byte[checked(argb.Length * 4)];
        for (var i = 0; i < argb.Length; i++)
        {
            var pixel = unchecked((uint)argb[i]);
            var offset = i * 4;
            rgba[offset] = (byte)(pixel >> 16);
            rgba[offset + 1] = (byte)(pixel >> 8);
            rgba[offset + 2] = (byte)pixel;
            rgba[offset + 3] = (byte)(pixel >> 24);
        }
        return rgba;
    }

    internal static int RgbaToArgb(byte red, byte green, byte blue, byte alpha) =>
        unchecked((int)((uint)alpha << 24 | (uint)red << 16 | (uint)green << 8 | blue));

    internal static CopyRegion ClipCopy(int sourceX, int sourceY, int width, int height,
        int destinationX, int destinationY, int sourceWidth, int sourceHeight, int destinationWidth, int destinationHeight)
    {
        if (width < 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height < 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (width == 0 || height == 0) return default;

        long sx = sourceX, sy = sourceY, dx = destinationX, dy = destinationY, w = width, h = height;
        if (sx < 0) { var delta = -sx; sx = 0; dx += delta; w -= delta; }
        if (sy < 0) { var delta = -sy; sy = 0; dy += delta; h -= delta; }
        if (dx < 0) { var delta = -dx; dx = 0; sx += delta; w -= delta; }
        if (dy < 0) { var delta = -dy; dy = 0; sy += delta; h -= delta; }
        w = Math.Min(w, sourceWidth - sx);
        h = Math.Min(h, sourceHeight - sy);
        w = Math.Min(w, destinationWidth - dx);
        h = Math.Min(h, destinationHeight - dy);
        if (w <= 0 || h <= 0) return default;
        return new CopyRegion(checked((int)sx), checked((int)sy), checked((int)dx), checked((int)dy), checked((int)w), checked((int)h));
    }

    internal static void RegisterTextureForTesting(TextureRep rep) => Textures.Add(rep.Handle, rep);
    internal static void ForgetTextureForTesting(int handle) => Textures.Remove(handle);
    internal static bool TextureRegisteredForTesting(int handle) => Textures.ContainsKey(handle);

    /// <summary>Adds a second caller handle for a registered texture, like GetBrushTexture does.</summary>
    internal static void RegisterTextureAliasForTesting(int alias, TextureRep rep)
    {
        rep.RetainCallerHandle();
        Textures.Add(alias, rep);
    }

    internal static int RegisterBufferForTesting(BufferState buffer, bool select = false)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        var handle = _nextTextureBufferHandle;
        _nextTextureBufferHandle = checked(handle - 1);
        TestBuffers.Add(handle, buffer);
        if (select) _selectedBuffer = handle;
        return handle;
    }

    internal static void UnregisterBufferForTesting(int handle)
    {
        if (TestBuffers.Remove(handle, out var buffer)) buffer.DiscardLock();
        if (_selectedBuffer == handle) _selectedBuffer = BackBufferHandle;
    }

    private static TextureRep GetTexture(int texture) => Textures.TryGetValue(texture, out var rep)
        ? rep : throw new ArgumentException($"Texture handle {texture} is invalid or has been freed.", nameof(texture));

    private static BufferState GetBuffer(int buffer)
    {
        if (buffer == BackBufferHandle)
        {
            _ = RequireRenderer();
            return BackBufferState.Instance;
        }
        if (buffer == FrontBufferHandle)
        {
            _ = RequireRenderer();
            return FrontBufferState.Instance;
        }
        if (TextureBuffers.TryGetValue(buffer, out var state) && !state.Rep.Disposed) return state;
        if (TestBuffers.TryGetValue(buffer, out var testBuffer)) return testBuffer;
        throw new ArgumentException($"Buffer handle {buffer} is invalid or has been freed.", nameof(buffer));
    }

    private static int ResolveBufferHandle(int buffer) => buffer == 0 ? _selectedBuffer : buffer;

    private static int ValidateFrame(TextureRep rep, int frame)
    {
        if ((uint)frame >= (uint)rep.Frames.Count)
            throw new ArgumentOutOfRangeException(nameof(frame), frame, $"Texture frame must be from 0 through {rep.Frames.Count - 1}.");
        return frame;
    }

    private static bool InBounds(BufferState buffer, int x, int y) =>
        x >= 0 && y >= 0 && x < buffer.Width && y < buffer.Height;

    private static int PixelOffset(BufferState buffer, int x, int y, string xParam = "x", string yParam = "y")
    {
        if (x < 0 || x >= buffer.Width) throw new ArgumentOutOfRangeException(xParam);
        if (y < 0 || y >= buffer.Height) throw new ArgumentOutOfRangeException(yParam);
        return checked((y * buffer.Width + x) * 4);
    }

    private static int ReadArgb(ReadOnlySpan<byte> pixels, int offset) =>
        RgbaToArgb(pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]);

    private static void WriteArgb(Span<byte> pixels, int offset, int argb)
    {
        pixels[offset] = (byte)(argb >> 16);
        pixels[offset + 1] = (byte)(argb >> 8);
        pixels[offset + 2] = (byte)argb;
        pixels[offset + 3] = (byte)((uint)argb >> 24);
    }

    private static void CopyPixelBytes(byte[] source, int sourceOffset, byte[] destination, int destinationOffset)
    {
        destination[destinationOffset] = source[sourceOffset];
        destination[destinationOffset + 1] = source[sourceOffset + 1];
        destination[destinationOffset + 2] = source[sourceOffset + 2];
        destination[destinationOffset + 3] = source[sourceOffset + 3];
    }

    private static byte[] CopyPixels(byte[] source, int sourceWidth, CopyRegion region)
    {
        var result = new byte[checked(region.Width * region.Height * 4)];
        var rowBytes = checked(region.Width * 4);
        for (var row = 0; row < region.Height; row++)
            Buffer.BlockCopy(source, checked(((region.SourceY + row) * sourceWidth + region.SourceX) * 4),
                result, row * rowBytes, rowBytes);
        return result;
    }

    private static void PastePixels(byte[] source, byte[] destination, int destinationWidth, CopyRegion region)
    {
        var rowBytes = checked(region.Width * 4);
        for (var row = 0; row < region.Height; row++)
            Buffer.BlockCopy(source, row * rowBytes, destination,
                checked(((region.DestinationY + row) * destinationWidth + region.DestinationX) * 4), rowBytes);
    }

    private static void DisposeIfUnreferenced(TextureRep rep)
    {
        if (rep.CallerHandles != 0 || rep.BindingReferences != 0 || rep.Disposed) return;
        DeselectBuffersOf(rep);
        foreach (var frame in rep.Frames)
        {
            // The canvas destructor ends an outstanding LockBuffer; the locked pixel copy dies with the buffer.
            if (TextureBuffers.Remove(frame.BufferHandle, out var buffer)) buffer.DiscardLock();
            frame.SampledResource.Dispose();
        }
        rep.Disposed = true;
    }

    /// <summary>Original bbFreeImage selects the front canvas when a frame being freed is the current canvas.</summary>
    private static void DeselectBuffersOf(TextureRep rep)
    {
        if (rep.Frames.Any(frame => frame.BufferHandle == _selectedBuffer)) _selectedBuffer = BackBufferHandle;
    }

    private static void ReleaseBinding(TextureRep rep)
    {
        if (rep.Disposed) return;
        if (rep.BindingReferences <= 0) throw new InvalidOperationException("Texture binding reference count is corrupt.");
        rep.BindingReferences--;
        DisposeIfUnreferenced(rep);
    }

    internal readonly record struct CopyRegion(int SourceX, int SourceY, int DestinationX, int DestinationY, int Width, int Height);

    internal sealed class TextureBinding : IDisposable
    {
        private readonly TextureRep _rep;
        private readonly TextureFrame _frame;
        private bool _disposed;

        internal TextureBinding(TextureRep rep, TextureFrame frame)
        {
            _rep = rep;
            _frame = frame;
        }

        internal D3D11Texture Resource => _frame.SampledResource;
        internal TextureRep Rep => _rep;
        internal int TexGen => (_rep.Flags & CubeMapTexture) != 0 ? 2 + (_rep.CubeMode & 7)
            : (_rep.Flags & SphereMapTexture) != 0 ? 1 : 0;
        internal int Frame => _frame.Index;
        internal int Blend => _rep.Blend;
        internal bool UseAlpha => (_rep.Flags & 2) != 0;
        internal bool AlphaOnly => (_rep.Flags & 3) == 2;
        internal bool Masked => (_rep.Flags & 4) != 0;
        internal bool ClampU => (_rep.Flags & 16) != 0;
        internal bool ClampV => (_rep.Flags & 32) != 0;
        internal Matrix3x2 UvTransform => _rep.UvTransform;
        internal int CoordinateSet => _rep.CoordinateSet;
        internal Vector4 BumpMatrix => new(_rep.BumpEnvMat[0, 0], _rep.BumpEnvMat[0, 1],
            _rep.BumpEnvMat[1, 0], _rep.BumpEnvMat[1, 1]);
        internal float BumpScale => _rep.BumpEnvScale;
        internal float BumpOffset => _rep.BumpEnvOffset;

        internal TextureBinding Retain()
        {
            ObjectDisposedException.ThrowIf(_disposed || _rep.Disposed, this);
            checked { _rep.BindingReferences++; }
            return new TextureBinding(_rep, _frame);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseBinding(_rep);
        }
    }

    // gxCanvas counts locks per surface. Only the outermost pair transfers pixels to and from the GPU.
    internal abstract class PixelBufferLock
    {
        private int _lockDepth;
        public byte[]? LockedPixels { get; private set; }

        protected abstract byte[] ReadPixels();
        protected abstract void UploadPixels(byte[] pixels);

        public void Lock()
        {
            if (_lockDepth == 0) LockedPixels = ReadPixels();
            checked { _lockDepth++; }
        }

        public void Unlock()
        {
            var pixels = LockedPixels ?? throw new InvalidOperationException("UnlockBuffer requires a matching LockBuffer call.");
            if (_lockDepth > 1)
            {
                _lockDepth--;
                return;
            }
            // Leave the final lock intact if the upload fails.
            UploadPixels(pixels);
            DiscardLock();
        }

        public void DiscardLock()
        {
            LockedPixels = null;
            _lockDepth = 0;
        }
    }

    internal abstract class BufferState : PixelBufferLock
    {
        // gxCanvas origin and viewport (gxcanvas.cpp:272-284): each buffer keeps its own 2D drawing state.
        public int OriginX, OriginY;
        public bool HasViewport;
        public int ViewportX, ViewportY, ViewportWidth, ViewportHeight;
        public abstract bool IsBackBuffer { get; }
        public abstract int Width { get; }
        public abstract int Height { get; }
        public abstract TextureFrame? Frame { get; }
        protected override byte[] ReadPixels() => RequireRenderer().ReadTexturePixels(Frame?.Resource);
        protected override void UploadPixels(byte[] pixels) =>
            RequireRenderer().UpdateTexturePixels(Frame?.Resource, 0, 0, Width, Height, pixels);
        protected virtual int ReadPixelUnlocked(int x, int y)
        {
            var pixel = RequireRenderer().ReadTexturePixel(Frame?.Resource, x, y);
            return RgbaToArgb(pixel.R, pixel.G, pixel.B, pixel.A);
        }
        protected virtual void WritePixelUnlocked(int x, int y, ReadOnlySpan<byte> rgba) =>
            RequireRenderer().UpdateTexturePixels(Frame?.Resource, x, y, 1, 1, rgba);
        protected virtual void CopyPixelUnlockedTo(BufferState destination, int sourceX, int sourceY,
            int destinationX, int destinationY) =>
            RequireRenderer().CopyTextureRegion(Frame?.Resource, destination.Frame?.Resource,
                sourceX, sourceY, destinationX, destinationY, 1, 1);

        internal int ReadUnlockedPixel(int x, int y) => ReadPixelUnlocked(x, y);
        internal void WriteUnlockedPixel(int x, int y, ReadOnlySpan<byte> rgba)
        {
            WritePixelUnlocked(x, y, rgba);
            ShowIfFrontBuffer(this);
        }
        internal void CopyUnlockedPixelTo(BufferState destination, int sourceX, int sourceY,
            int destinationX, int destinationY)
        {
            CopyPixelUnlockedTo(destination, sourceX, sourceY, destinationX, destinationY);
            ShowIfFrontBuffer(destination);
        }
    }

    private sealed class BackBufferState : BufferState
    {
        public static BackBufferState Instance { get; } = new();
        public override bool IsBackBuffer => true;
        public override int Width => _width;
        public override int Height => _height;
        public override TextureFrame? Frame => null;
    }

    private sealed class BufferTextureState(int bufferHandle, TextureRep rep, int frameIndex, TextureFrame frame) : BufferState
    {
        public int BufferHandle { get; } = bufferHandle;
        public TextureRep Rep { get; } = rep;
        public int FrameIndex { get; } = frameIndex;
        public override bool IsBackBuffer => false;
        public override int Width => Rep.Width;
        public override int Height => Rep.Height;
        public override TextureFrame Frame => frame;
    }

    internal sealed class TextureRep(int handle, int width, int height, int flags, List<TextureFrame> frames)
    {
        public int Handle { get; } = handle;
        public int Width { get; } = width;
        public int Height { get; } = height;
        public int Flags { get; } = flags;
        public string SourceName { get; set; } = string.Empty;
        public List<TextureFrame> Frames { get; } = frames;
        public int Blend { get; set; } = 2;
        public float[,] BumpEnvMat { get; } = new float[2, 2];
        public float BumpEnvScale { get; set; }
        public float BumpEnvOffset { get; set; }
        public Vector2 Scale { get; set; } = Vector2.One;
        public Vector2 Position { get; set; }
        public float Rotation { get; set; }
        public int CoordinateSet { get; set; }
        // gxCanvas starts cube maps reflecting in world space (CUBEMODE_REFLECTION|CUBESPACE_WORLD).
        public int CubeMode { get; set; } = 1;
        public Matrix3x2 UvTransform { get; private set; } = Matrix3x2.Identity;
        public void UpdateTransform()
        {
            var c = MathF.Cos(Rotation);
            var s = MathF.Sin(Rotation);
            UvTransform = new Matrix3x2(c * Scale.X, -s * Scale.Y,
                s * Scale.X, c * Scale.Y, Position.X, Position.Y);
        }
        public int BindingReferences { get; set; }
        public int CallerHandles { get; set; } = 1;
        public bool Disposed { get; set; }
        internal void RetainCallerHandle()
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            checked { CallerHandles++; }
        }
        internal void ReleaseCallerHandle()
        {
            if (CallerHandles <= 0) throw new InvalidOperationException("Texture handle reference count is corrupt.");
            CallerHandles--;
        }
    }

    internal sealed class TextureFrame(D3D11Texture resource, int bufferHandle)
    {
        /// <summary>What buffer commands draw on: the texture, or a cube map's selected face.</summary>
        public D3D11Texture Resource => resource.IsCube ? resource.CubeFace(CubeFace) : resource;
        /// <summary>What materials sample: the texture, or the whole cube map.</summary>
        public D3D11Texture SampledResource => resource;
        public int CubeFace { get; set; }
        public int BufferHandle { get; } = bufferHandle;
        public int Index { get; set; }
    }
}
