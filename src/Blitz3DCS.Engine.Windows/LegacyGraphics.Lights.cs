using System.Numerics;
using Blitz3DCS.Engine;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private const int MaximumVisibleLights = 8;
    private static readonly Dictionary<int, LightState> LightEntities = [];
    private static readonly List<int> LightTraversal = [];
    private static Vector3 _ambientLight = new(127 / 255f);

    /// <summary>Sets scene ambient light from 0-255 RGB values, packed like gxScene::setAmbient.</summary>
    public static void AmbientLight(float red, float green, float blue)
    {
        CheckThreadIfStarted();
        _ambientLight = LegacyPackedColor(red, green, blue);
    }

    /// <summary>Creates a point (2) or spot (3) light entity; gxLight makes any other type directional.</summary>
    public static int CreateLight(int type = 1, int parent = 0)
    {
        CheckThreadIfStarted();
        if (type is not (2 or 3)) type = 1;
        var scene = RequireScene();
        var entity = scene.CreatePivot(parent);
        LightEntities.Add(entity, new LightState(type));
        return entity;
    }

    /// <summary>Sets the light diffuse color using legacy 0-255 RGB channel values.</summary>
    public static void LightColor(int light, float red, float green, float blue)
    {
        CheckThreadIfStarted();
        // D3D light colours are unclamped floats: above 255 brightens, below zero darkens.
        var state = GetLightState(light);
        state.Color = new Vector3(red / 255f, green / 255f, blue / 255f);
    }

    /// <summary>Sets the source linear attenuation divisor for a point or spot light.</summary>
    public static void LightRange(int light, float range)
    {
        CheckThreadIfStarted();
        // gxLight::setRange stores the attenuation 1/range for any value.
        GetLightState(light).Range = range;
    }

    /// <summary>Sets spotlight cone angles in degrees, clamped to the source [inner, outer] limits.</summary>
    public static void LightConeAngles(int light, float innerAngle, float outerAngle)
    {
        CheckThreadIfStarted();
        var inner = DegreesToRadians(innerAngle);
        var outer = DegreesToRadians(outerAngle);
        if (inner < 0) inner = 0;
        else if (inner > MathF.PI) inner = MathF.PI;
        if (outer < inner) outer = inner;
        else if (outer > MathF.PI) outer = MathF.PI;
        var state = GetLightState(light);
        state.InnerConeRadians = inner;
        state.OuterConeRadians = outer;
    }

    /// <summary>Stores entity render flags for subsequent D3D11 lighting support.</summary>
    private static void EntityFXCore(int entity, int effects)
    {
        CheckThreadIfStarted();
        GetMesh(entity).Material.Effects = effects;
    }

    /// <summary>Stores one of the legacy blend modes (replace, alpha, multiply, add, DOT3, multiply2).</summary>
    public static void EntityBlend(int entity, int blend)
    {
        CheckThreadIfStarted();
        // bbEntityBlend stores any value; the renderer keeps the previous blend state for one it does not name.
        GetMesh(entity).Material.Blend = blend;
    }

    /// <summary>Stores the legacy shininess; gxScene clamps only the specular colour, not the power.</summary>
    public static void EntityShininess(int entity, float shininess)
    {
        CheckThreadIfStarted();
        GetMesh(entity).Material.Shininess = shininess;
    }

    internal static Vector3 AmbientLightForRendering => _ambientLight;

    /// <summary>Copies up to the first eight visible lights in scene hierarchy order into caller storage.</summary>
    internal static int CopyVisibleLightsForRendering(Span<LegacyLightSnapshot> destination)
    {
        CheckThreadIfStarted();
        var scene = RequireScene();
        var capacity = Math.Min(destination.Length, MaximumVisibleLights);
        var count = 0;
        if (LightEntities.Count == 0) return 0;
        scene.CopyVisibleEntityIds(LightTraversal);
        foreach (var entity in LightTraversal)
        {
            if (count == capacity) break;
            if (!LightEntities.TryGetValue(entity, out var state)) continue;
            var transform = scene.GetRenderTransform(entity);
            destination[count++] = new LegacyLightSnapshot(
                entity,
                state.Type,
                state.Color,
                state.Range,
                1f / state.Range,
                state.InnerConeRadians,
                state.OuterConeRadians,
                ToVector3(transform.Position),
                ToVector3(transform.BasisZ));
        }
        return count;
    }

    /// <summary>Copies per-light state after SceneGraph has created the copied entity ID.</summary>
    internal static void CopyLightState(int sourceEntity, int copiedEntity)
    {
        if (LightEntities.TryGetValue(sourceEntity, out var source))
            LightEntities.Add(copiedEntity, source.Copy());
    }

    /// <summary>Removes per-light state while freeing an entity subtree.</summary>
    internal static void ForgetLightState(int entity) => LightEntities.Remove(entity);

    internal static void ResetLightStateForTesting()
    {
        LightEntities.Clear();
        LightTraversal.Clear();
        _ambientLight = new Vector3(127 / 255f);
    }

    internal static LegacyLightSnapshot GetLightForTesting(int light)
    {
        var state = GetLightState(light);
        var transform = RequireScene().GetWorldTransform(light);
        return new LegacyLightSnapshot(light, state.Type, state.Color, state.Range, 1f / state.Range,
            state.InnerConeRadians, state.OuterConeRadians, ToVector3(transform.Position), ToVector3(transform.BasisZ));
    }

    internal static (int Effects, int Blend, float Shininess) GetEntityRenderSettingsForTesting(int entity)
    {
        var material = GetMesh(entity).Material;
        return (material.Effects, material.Blend, material.Shininess);
    }

    private static LightState GetLightState(int light) => LightEntities.TryGetValue(light, out var state)
        ? state
        : throw new ArgumentException($"Light entity {light} is invalid or has been freed.", nameof(light));

    /// <summary>
    /// gxScene packs a colour as (int(r*255) &lt;&lt; 16) | (int(g*255) &lt;&lt; 8) | int(b*255) after the command scaled it by
    /// 1/255, so an out-of-range channel overflows into its neighbours instead of failing.
    /// </summary>
    private static Vector3 LegacyPackedColor(float red, float green, float blue)
    {
        var packed = (LegacyColorInt(red) << 16) | (LegacyColorInt(green) << 8) | LegacyColorInt(blue);
        return new Vector3(((packed >> 16) & 255) / 255f, ((packed >> 8) & 255) / 255f, (packed & 255) / 255f);
    }

    // The x86 float-to-int conversion yields int.MinValue for NaN and values outside the int range.
    private static int LegacyColorInt(float value)
    {
        return LegacyTruncate(value * (1f / 255f) * 255f);
    }

    private static Vector3 ToVector3(SceneVector3 value) => new(value.X, value.Y, value.Z);

    private sealed class LightState(int type)
    {
        public int Type { get; } = type;
        public Vector3 Color { get; set; } = Vector3.One;
        public float Range { get; set; } = 1000;
        public float InnerConeRadians { get; set; }
        public float OuterConeRadians { get; set; } = MathF.PI / 2;

        public LightState Copy() => new(Type)
        {
            Color = Color,
            Range = Range,
            InnerConeRadians = InnerConeRadians,
            OuterConeRadians = OuterConeRadians
        };
    }
}

internal readonly record struct LegacyLightSnapshot(
    int Entity,
    int Type,
    Vector3 Color,
    float Range,
    float LinearAttenuation,
    float InnerConeRadians,
    float OuterConeRadians,
    Vector3 Position,
    Vector3 Direction);
