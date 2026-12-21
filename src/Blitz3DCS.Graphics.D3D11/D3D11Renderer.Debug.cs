using System.Text;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Direct3D11.Debug;
using Vortice.DXGI;

namespace Blitz3DCS.Graphics.D3D11;

public sealed unsafe partial class D3D11Renderer
{
    private const uint DxgiErrorDeviceRemoved = 0x887A0005;
    private const uint DxgiErrorDeviceReset = 0x887A0007;
    private const uint DxgiStatusOccluded = 0x087A0001;

    private ID3D11Debug? _debug;
    private ID3D11InfoQueue? _infoQueue;
    private bool _debugLayerEnabled;
    private bool _deviceLost;
    private bool _lastPresentOccluded;

    internal bool DebugLayerEnabled => _debugLayerEnabled;
    internal bool LastPresentOccluded => _lastPresentOccluded;

    internal static bool IsDebugLayerRequested() =>
        string.Equals(Environment.GetEnvironmentVariable("BLITZCS_D3D11_DEBUG"), "1", StringComparison.Ordinal);

    internal static bool IsDeviceLostResult(Result result)
    {
        var code = unchecked((uint)result.Code);
        return code == DxgiErrorDeviceRemoved || code == DxgiErrorDeviceReset;
    }

    internal static bool IsOccludedResult(Result result) =>
        unchecked((uint)result.Code) == DxgiStatusOccluded;

    private void AttachDebugLayerIfEnabled()
    {
        if (!_debugLayerEnabled || _device is null) return;
        _debug = _device.QueryInterfaceOrNull<ID3D11Debug>();
        _infoQueue = _device.QueryInterfaceOrNull<ID3D11InfoQueue>();
    }

    private void ReleaseDebugLayer()
    {
        _infoQueue?.Dispose();
        _infoQueue = null;
        _debug?.Dispose();
        _debug = null;
    }

    private void HandlePresentResult(Result result)
    {
        _lastPresentOccluded = IsOccludedResult(result);
        if (IsDeviceLostResult(result))
        {
            _deviceLost = true;
            return;
        }
        result.CheckError();
    }

    /// <summary>Drains all queued D3D11 debug-layer messages, classifying errors and warnings.</summary>
    internal (int Errors, int Warnings, string[] Messages) DrainDebugMessages()
    {
        CheckAccessNoFlush();
        if (_infoQueue is null) return (0, 0, []);

        var count = _infoQueue.NumStoredMessagesAllowedByRetrievalFilter;
        if (count == 0) return (0, 0, []);

        var messages = new List<string>((int)Math.Min(count, 1024));
        var errors = 0;
        var warnings = 0;
        for (ulong i = 0; i < count; i++)
        {
            var message = _infoQueue.GetMessage(i);
            var severity = message.Severity;
            if (severity is MessageSeverity.Corruption or MessageSeverity.Error) errors++;
            else if (severity == MessageSeverity.Warning) warnings++;
            if (messages.Count < 1024)
                messages.Add($"[{severity}/{message.Category}/{message.Id}] {message.Description}");
        }
        _infoQueue.ClearStoredMessages();
        return (errors, warnings, messages.ToArray());
    }

    /// <summary>Reports live D3D11 objects via the debug layer after graphics resources are released.</summary>
    internal void ReportLiveObjectsForTesting()
    {
        if (_debug is null) return;
        _debug.ReportLiveDeviceObjects(ReportLiveDeviceObjectFlags.Detail | ReportLiveDeviceObjectFlags.IgnoreInternal);
    }

    /// <summary>Lists any owned COM fields that remain non-null after ReleaseGraphicsResources.</summary>
    internal string[] ListUnreleasedFieldsForTesting()
    {
        var live = new List<string>();
        void Check(object? field, string name)
        {
            if (field is not null) live.Add(name);
        }

        Check(_swapChain, nameof(_swapChain));
        Check(_device, nameof(_device));
        Check(_context, nameof(_context));
        Check(_context1, nameof(_context1));
        Check(_renderTarget, nameof(_renderTarget));
        Check(_depthTexture, nameof(_depthTexture));
        Check(_depthView, nameof(_depthView));
        Check(_antialiasColorTexture, nameof(_antialiasColorTexture));
        Check(_vertexShader, nameof(_vertexShader));
        Check(_blitVertexShader, nameof(_blitVertexShader));
        Check(_instancedVertexShader, nameof(_instancedVertexShader));
        Check(_colorPixelShader, nameof(_colorPixelShader));
        Check(_clearVertexShader, nameof(_clearVertexShader));
        Check(_clearPixelShader, nameof(_clearPixelShader));
        Check(_clearDepthState, nameof(_clearDepthState));
        Check(_texturedPixelShader, nameof(_texturedPixelShader));
        Check(_inputLayout, nameof(_inputLayout));
        Check(_blitInputLayout, nameof(_blitInputLayout));
        Check(_alphaBlendState, nameof(_alphaBlendState));
        Check(_multiplyBlendState, nameof(_multiplyBlendState));
        Check(_additiveBlendState, nameof(_additiveBlendState));
        Check(_noCullRasterizerState, nameof(_noCullRasterizerState));
        Check(_wireframeRasterizerState, nameof(_wireframeRasterizerState));
        Check(_scissorRasterizerState, nameof(_scissorRasterizerState));
        Check(_wireframeNoCullRasterizerState, nameof(_wireframeNoCullRasterizerState));
        Check(_flippedRasterizerState, nameof(_flippedRasterizerState));
        Check(_flippedWireframeRasterizerState, nameof(_flippedWireframeRasterizerState));
        Check(_readOnlyDepthState, nameof(_readOnlyDepthState));
        Check(_disabledDepthState, nameof(_disabledDepthState));
        Check(_vertexBuffer, nameof(_vertexBuffer));
        Check(_indexBuffer, nameof(_indexBuffer));
        Check(_transformBuffer, nameof(_transformBuffer));
        Check(_materialBuffer, nameof(_materialBuffer));
        Check(_lightingBuffer, nameof(_lightingBuffer));
        Check(_objectBuffer, nameof(_objectBuffer));
        Check(_blitVertexBuffer, nameof(_blitVertexBuffer));
        Check(_blitScratch, nameof(_blitScratch));
        Check(_blitScratchView, nameof(_blitScratchView));
        Check(_frontBuffer, nameof(_frontBuffer));
        Check(_frontBufferSave, nameof(_frontBufferSave));
        Check(_debug, nameof(_debug));
        Check(_infoQueue, nameof(_infoQueue));
        for (var i = 0; i < _textureSamplers.Length; i++)
            Check(_textureSamplers[i], $"{nameof(_textureSamplers)}[{i}]");
        if (_meshes.Count != 0) live.Add($"{nameof(_meshes)}({_meshes.Count})");
        if (_textures.Count != 0) live.Add($"{nameof(_textures)}({_textures.Count})");
        return live.ToArray();
    }
}
