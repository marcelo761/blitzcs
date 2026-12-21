using System.Numerics;
using Blitz3DCS.Engine;
using Blitz3DCS.Engine.Windows;

namespace VulkanParity;

internal sealed record ParityScene(string Name, Func<int, int, byte[]> Run);

internal static class ParityScenes
{
    public static readonly IReadOnlyList<ParityScene> All =
    [
        // A. Core 3D & Camera
        Scene("01_clear_cls_color", S01_ClearClsColor),
        Scene("02_cube_unlit_perspective", S02_CubeUnlitPerspective),
        Scene("03_cube_ortho", S03_CubeOrtho),
        Scene("04_camera_zoom_range", S04_CameraZoomRange),
        Scene("05_multi_camera_viewport", S05_MultiCameraViewport),

        // B. Fog
        Scene("06_fog_linear_basic", S06_FogLinearBasic),
        Scene("07_fog_negative_start", S07_FogNegativeStart),
        Scene("08_fog_nofog_fx", S08_FogNoFogFx),
        Scene("09_fog_degenerate_range", S09_FogDegenerateRange),
        Scene("10_fog_inverted_range", S10_FogInvertedRange),
        Scene("11_fog_alpha_blend", S11_FogAlphaBlend),

        // C. Lighting & Specular
        Scene("12_light_ambient_only", S12_LightAmbientOnly),
        Scene("13_light_directional", S13_LightDirectional),
        Scene("14_light_point_attenuation", S14_LightPointAttenuation),
        Scene("15_light_spot_cone", S15_LightSpotCone),
        Scene("16_light_shininess_specular", S16_LightShininessSpecular),
        Scene("17_light_eight_lights", S17_LightEightLights),
        Scene("18_light_condlight_emissive", S18_LightCondlightEmissive),
        Scene("19_light_degenerate_normal", S19_LightDegenerateNormal),

        // D. EntityFX & Rasterizer
        Scene("20_fx_fullbright_vs_lit", S20_FxFullbrightVsLit),
        Scene("21_fx_vertex_color", S21_FxVertexColor),
        Scene("22_fx_flat_shading", S22_FxFlatShading),
        Scene("23_fx_twosided_cull", S23_FxTwoSidedCull),
        Scene("24_fx_vertex_alpha", S24_FxVertexAlpha),
        Scene("25_fx_combinations", S25_FxCombinations),
        Scene("26_wireframe", S26_Wireframe),

        // E. Entity Blends & Transparency Order
        Scene("27_blend_replace_alpha", S27_BlendReplaceAlpha),
        Scene("28_blend_multiply", S28_BlendMultiply),
        Scene("29_blend_additive", S29_BlendAdditive),
        Scene("30_blend_all_interleaved", S30_BlendAllInterleaved),
        Scene("31_transparency_depth_order", S31_TransparencyDepthOrder),
        Scene("32_autofade", S32_Autofade),

        // F. Textures, Flags, Blends, Mipmaps, UVs
        Scene("33_tex_blend_0_none", (w, h) => TexBlendScene(w, h, 0)),
        Scene("34_tex_blend_1_alpha", (w, h) => TexBlendScene(w, h, 1)),
        Scene("35_tex_blend_2_multiply", (w, h) => TexBlendScene(w, h, 2)),
        Scene("36_tex_blend_3_add", (w, h) => TexBlendScene(w, h, 3)),
        Scene("37_tex_blend_4_dot3", (w, h) => TexBlendScene(w, h, 4)),
        Scene("38_tex_blend_5_multiply2x", (w, h) => TexBlendScene(w, h, 5)),
        Scene("39_tex_blend_6_bump", S39_TexBlendBump),
        Scene("40_tex_clamp_modes", S40_TexClampModes),
        Scene("41_tex_alpha_and_masked", S41_TexAlphaAndMasked),
        Scene("42_tex_alpha_from_colour", S42_TexAlphaFromColour),
        Scene("43_tex_mipmap_distance", S43_TexMipmapDistance),
        Scene("44_tex_lod_bias", S44_TexLodBias),
        Scene("45_tex_uv_transform", S45_TexUvTransform),
        Scene("46_tex_second_uv_set", S46_TexSecondUvSet),

        // G. Multitexture
        Scene("47_multitex_2_stages", S47_Multitex2Stages),
        Scene("48_multitex_4_stages", S48_Multitex4Stages),
        Scene("49_multitex_8_stages", S49_Multitex8Stages),

        // H. Sphere Maps & Cube Maps
        Scene("50_spheremap", S50_SphereMap),
        Scene("51_cubemap_reflection_world", (w, h) => CubeMapScene(w, h, 1)),
        Scene("52_cubemap_normal_world", (w, h) => CubeMapScene(w, h, 2)),
        Scene("53_cubemap_position_world", (w, h) => CubeMapScene(w, h, 3)),
        Scene("54_cubemap_camera_space", S54_CubeMapCameraSpace),
        Scene("55_cubemap_face_update", S55_CubeMapFaceUpdate),

        // I. Sprites, Terrain, Mirrors, Dynamic Meshes
        Scene("56_sprites_view_modes", S56_SpritesViewModes),
        Scene("57_sprite_handles", S57_SpriteHandles),
        Scene("58_terrain_basic", S58_TerrainBasic),
        Scene("59_mirror_reflection", S59_MirrorReflection),
        Scene("60_dynamic_mesh_streaming", S60_DynamicMeshStreaming),
        Scene("61_partial_mesh_update", S61_PartialMeshUpdate),

        // J. 2D Drawing, Buffers, Fonts, Render Targets, MSAA
        Scene("62_lockbuffer_writepixelfast", S62_LockBufferWritePixelFast),
        Scene("63_copyrect_and_selfcopy", S63_CopyRectAndSelfCopy),
        Scene("64_drawimage_clip_viewport", S64_DrawImageClipViewport),
        Scene("65_fonts_text_2d", S65_FontsText2D),
        Scene("66_rendertarget_depth_and_nodepth", S66_RenderTargetDepthAndNoDepth),
        Scene("67_frontbuffer_copy", S67_FrontBufferCopy),
        Scene("68_antialias_msaa", S68_AntialiasMsaa),

        // K. SCP:CB Red-Dots & Smoke-Room Reproducers
        Scene("69_scpcb_red_dot_mipmap_alpha", S69_ScpcbRedDotMipmapAlpha),
        Scene("70_scpcb_red_dot_subrect_upload", S70_ScpcbRedDotSubrectUpload),
        Scene("71_scpcb_smoke_particles_order", S71_ScpcbSmokeParticlesOrder),
        Scene("72_scpcb_alpha_color_edges", S72_ScpcbAlphaColorEdges),
    ];

    private static ParityScene Scene(string name, Action<int, int> draw) =>
        new(name, (w, h) =>
        {
            LegacyGraphics.SetBuffer(LegacyGraphics.BackBuffer());
            draw(w, h);
            return Program.ReadBackbufferRgba(w, h);
        });

    private static int SetupCam(int r = 16, int g = 24, int b = 36, float z = -5)
    {
        var cam = LegacyGraphics.CreateCamera();
        LegacyGraphics.CameraClsColor(cam, r, g, b);
        LegacyGraphics.CameraRange(cam, 0.1f, 100f);
        LegacyScene.Current.PositionEntity(cam, 0, 0, z);
        return cam;
    }

    private static int MakeCheckerTex(int size, int flags, uint c1, uint c2, int cell = 4)
    {
        var tex = LegacyGraphics.CreateTexture(size, size, flags);
        var buf = LegacyGraphics.TextureBuffer(tex);
        LegacyGraphics.LockBuffer(buf);
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                LegacyGraphics.WritePixelFast(x, y, unchecked((int)(((x / cell + y / cell) & 1) == 0 ? c1 : c2)), buf);
        LegacyGraphics.UnlockBuffer(buf);
        return tex;
    }

    private static int MakeGradTex(int size, int flags, Func<int, int, uint> fn)
    {
        var tex = LegacyGraphics.CreateTexture(size, size, flags);
        var buf = LegacyGraphics.TextureBuffer(tex);
        LegacyGraphics.LockBuffer(buf);
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                LegacyGraphics.WritePixelFast(x, y, unchecked((int)fn(x, y)), buf);
        LegacyGraphics.UnlockBuffer(buf);
        return tex;
    }

    private static int MakeQuad(float halfW = 1, float halfH = 1, float uMax = 1, float vMax = 1)
    {
        var mesh = LegacyGraphics.CreateMesh();
        var s = LegacyGraphics.CreateSurface(mesh);
        var v0 = LegacyGraphics.AddVertex(s, -halfW, halfH, 0, 0, 0);
        var v1 = LegacyGraphics.AddVertex(s, halfW, halfH, 0, uMax, 0);
        var v2 = LegacyGraphics.AddVertex(s, halfW, -halfH, 0, uMax, vMax);
        var v3 = LegacyGraphics.AddVertex(s, -halfW, -halfH, 0, 0, vMax);
        for (var i = 0; i < 4; i++) LegacyGraphics.VertexNormal(s, i, 0, 0, -1);
        LegacyGraphics.AddTriangle(s, v0, v1, v2);
        LegacyGraphics.AddTriangle(s, v0, v2, v3);
        return mesh;
    }

    private static uint Rgba(int r, int g, int b, int a = 255) =>
        (uint)(((a & 255) << 24) | ((r & 255) << 16) | ((g & 255) << 8) | (b & 255));

    // --- A. Core 3D & Camera ---
    private static void S01_ClearClsColor(int w, int h)
    {
        SetupCam(42, 133, 211);
        LegacyGraphics.RenderWorld();
    }

    private static void S02_CubeUnlitPerspective(int w, int h)
    {
        SetupCam();
        var cube = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(cube, 1 | 2);
        LegacyGraphics.EntityColor(cube, 220, 120, 60);
        LegacyScene.Current.TurnEntity(cube, 22, 35, 10);
        LegacyGraphics.RenderWorld();
    }

    private static void S03_CubeOrtho(int w, int h)
    {
        var cam = SetupCam();
        LegacyGraphics.CameraProjMode(cam, 2);
        LegacyGraphics.CameraZoom(cam, 0.5f);
        var cube = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(cube, 1);
        LegacyGraphics.EntityColor(cube, 90, 210, 140);
        LegacyScene.Current.TurnEntity(cube, 30, 45, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S04_CameraZoomRange(int w, int h)
    {
        var cam = SetupCam(10, 10, 20, -6);
        LegacyGraphics.CameraZoom(cam, 2.2f);
        LegacyGraphics.CameraRange(cam, 4.5f, 7.2f);
        var near = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(near, 1);
        LegacyGraphics.EntityColor(near, 255, 0, 0);
        LegacyScene.Current.PositionEntity(near, -0.7f, 0, 0);
        LegacyScene.Current.TurnEntity(near, 15, 25, 0);
        var far = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(far, 1);
        LegacyGraphics.EntityColor(far, 0, 255, 120);
        LegacyScene.Current.PositionEntity(far, 0.7f, 0, 1.5f);
        LegacyScene.Current.TurnEntity(far, 20, -25, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S05_MultiCameraViewport(int w, int h)
    {
        var cam1 = LegacyGraphics.CreateCamera();
        LegacyGraphics.CameraClsColor(cam1, 20, 40, 80);
        LegacyGraphics.CameraViewport(cam1, 0, 0, w, h);
        LegacyGraphics.EntityOrder(cam1, 0);
        LegacyScene.Current.PositionEntity(cam1, 0, 0, -5);

        var cam2 = LegacyGraphics.CreateCamera();
        LegacyGraphics.CameraClsColor(cam2, 120, 30, 30);
        LegacyGraphics.CameraViewport(cam2, w / 4, h / 4, w / 2, h / 2);
        LegacyGraphics.CameraClsMode(cam2, 1, 1);
        LegacyGraphics.EntityOrder(cam2, 1);
        LegacyScene.Current.PositionEntity(cam2, 0, 0, -3.5f);

        var cube = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(cube, 1);
        LegacyGraphics.EntityColor(cube, 230, 220, 70);
        LegacyScene.Current.TurnEntity(cube, 20, 30, 0);
        LegacyGraphics.RenderWorld();
    }

    // --- B. Fog ---
    private static void S06_FogLinearBasic(int w, int h)
    {
        var cam = SetupCam(100, 140, 180, -4);
        LegacyGraphics.CameraFogMode(cam, 1);
        LegacyGraphics.CameraFogColor(cam, 100, 140, 180);
        LegacyGraphics.CameraFogRange(cam, 3, 14);
        for (var i = 0; i < 5; i++)
        {
            var c = LegacyGraphics.CreateCube();
            LegacyGraphics.EntityFX(c, 1);
            LegacyGraphics.EntityColor(c, 220, 40, 40);
            LegacyScene.Current.PositionEntity(c, -2.0f + i * 1.0f, 0, i * 2.5f);
            LegacyScene.Current.TurnEntity(c, 15, 25, 0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S07_FogNegativeStart(int w, int h)
    {
        var cam = SetupCam(20, 180, 100, -4);
        LegacyGraphics.CameraFogMode(cam, 1);
        LegacyGraphics.CameraFogColor(cam, 20, 180, 100);
        LegacyGraphics.CameraFogRange(cam, -5, 10);
        for (var i = 0; i < 4; i++)
        {
            var c = LegacyGraphics.CreateCube();
            LegacyGraphics.EntityFX(c, 1);
            LegacyGraphics.EntityColor(c, 240, 50, 50);
            LegacyScene.Current.PositionEntity(c, -1.8f + i * 1.2f, 0, i * 2.0f);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S08_FogNoFogFx(int w, int h)
    {
        var cam = SetupCam(40, 60, 120, -4);
        LegacyGraphics.CameraFogMode(cam, 1);
        LegacyGraphics.CameraFogColor(cam, 200, 200, 230);
        LegacyGraphics.CameraFogRange(cam, 2, 7);
        var a = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(a, 1);
        LegacyGraphics.EntityColor(a, 220, 40, 40);
        LegacyScene.Current.PositionEntity(a, -1.3f, 0, 2);
        var b = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(b, 1 | 8);
        LegacyGraphics.EntityColor(b, 220, 40, 40);
        LegacyScene.Current.PositionEntity(b, 1.3f, 0, 2);
        LegacyGraphics.RenderWorld();
    }

    private static void S09_FogDegenerateRange(int w, int h)
    {
        var cam = SetupCam(10, 10, 30, -4);
        LegacyGraphics.CameraFogMode(cam, 1);
        LegacyGraphics.CameraFogColor(cam, 220, 220, 20);
        LegacyGraphics.CameraFogRange(cam, 5, 5);
        var a = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(a, 1);
        LegacyGraphics.EntityColor(a, 50, 100, 250);
        LegacyScene.Current.PositionEntity(a, -1.2f, 0, 0);
        var b = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(b, 1);
        LegacyGraphics.EntityColor(b, 50, 100, 250);
        LegacyScene.Current.PositionEntity(b, 1.2f, 0, 3);
        LegacyGraphics.RenderWorld();
    }

    private static void S10_FogInvertedRange(int w, int h)
    {
        var cam = SetupCam(10, 10, 30, -4);
        LegacyGraphics.CameraFogMode(cam, 1);
        LegacyGraphics.CameraFogColor(cam, 255, 100, 0);
        LegacyGraphics.CameraFogRange(cam, 10, 3);
        for (var i = 0; i < 4; i++)
        {
            var c = LegacyGraphics.CreateCube();
            LegacyGraphics.EntityFX(c, 1);
            LegacyGraphics.EntityColor(c, 40, 180, 240);
            LegacyScene.Current.PositionEntity(c, -1.8f + i * 1.2f, 0, i * 2.0f);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S11_FogAlphaBlend(int w, int h)
    {
        var cam = SetupCam(60, 80, 100, -4);
        LegacyGraphics.CameraFogMode(cam, 1);
        LegacyGraphics.CameraFogColor(cam, 180, 190, 200);
        LegacyGraphics.CameraFogRange(cam, 2, 10);
        var bg = MakeQuad(4, 4);
        LegacyGraphics.EntityFX(bg, 1 | 16);
        LegacyGraphics.EntityColor(bg, 30, 50, 140);
        LegacyScene.Current.PositionEntity(bg, 0, 0, 3);
        var q1 = MakeQuad(1, 1);
        LegacyGraphics.EntityFX(q1, 1 | 16);
        LegacyGraphics.EntityColor(q1, 255, 80, 80);
        LegacyGraphics.EntityBlend(q1, 1);
        LegacyGraphics.EntityAlpha(q1, 0.6f);
        LegacyScene.Current.PositionEntity(q1, -0.7f, 0, 0);
        var q2 = MakeQuad(1, 1);
        LegacyGraphics.EntityFX(q2, 1 | 16);
        LegacyGraphics.EntityColor(q2, 80, 255, 80);
        LegacyGraphics.EntityBlend(q2, 3);
        LegacyGraphics.EntityAlpha(q2, 0.7f);
        LegacyScene.Current.PositionEntity(q2, 0.7f, 0, 1);
        LegacyGraphics.RenderWorld();
    }

    // --- C. Lighting & Specular ---
    private static void S12_LightAmbientOnly(int w, int h)
    {
        SetupCam(0, 0, 0, -4);
        LegacyGraphics.AmbientLight(180, 90, 45);
        var s = LegacyGraphics.CreateSphere(16);
        LegacyGraphics.EntityColor(s, 255, 255, 255);
        LegacyGraphics.RenderWorld();
    }

    private static void S13_LightDirectional(int w, int h)
    {
        SetupCam(8, 8, 16, -4);
        LegacyGraphics.AmbientLight(24, 24, 32);
        var l = LegacyGraphics.CreateLight(1);
        LegacyGraphics.LightColor(l, 255, 220, 180);
        LegacyScene.Current.RotateEntity(l, 35, -40, 0);
        var s = LegacyGraphics.CreateSphere(20);
        LegacyGraphics.EntityColor(s, 200, 210, 255);
        LegacyGraphics.RenderWorld();
    }

    private static void S14_LightPointAttenuation(int w, int h)
    {
        SetupCam(0, 0, 0, -7);
        LegacyGraphics.AmbientLight(16, 16, 16);
        var l = LegacyGraphics.CreateLight(2);
        LegacyGraphics.LightColor(l, 255, 180, 80);
        LegacyGraphics.LightRange(l, 3.0f);
        LegacyScene.Current.PositionEntity(l, -1.5f, 1.0f, -2.0f);
        for (var i = 0; i < 5; i++)
        {
            var s = LegacyGraphics.CreateSphere(16);
            LegacyGraphics.EntityColor(s, 240, 240, 240);
            LegacyScene.Current.ScaleEntity(s, 0.7f, 0.7f, 0.7f);
            LegacyScene.Current.PositionEntity(s, -3.2f + i * 1.6f, 0, 0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S15_LightSpotCone(int w, int h)
    {
        SetupCam(0, 0, 0, -5);
        LegacyGraphics.AmbientLight(16, 16, 20);
        var l = LegacyGraphics.CreateLight(3);
        LegacyGraphics.LightColor(l, 255, 240, 150);
        LegacyGraphics.LightRange(l, 10f);
        LegacyGraphics.LightConeAngles(l, 18, 42);
        LegacyScene.Current.PositionEntity(l, 0, 0, -3.5f);
        LegacyScene.Current.RotateEntity(l, 10, -15, 0);
        var wall = LegacyGraphics.CreateMesh();
        var surf = LegacyGraphics.CreateSurface(wall);
        const int n = 16;
        for (var y = 0; y <= n; y++)
            for (var x = 0; x <= n; x++)
            {
                var v = LegacyGraphics.AddVertex(surf, -3 + x * 6f / n, -3 + y * 6f / n, 0, 0, 0);
                LegacyGraphics.VertexNormal(surf, v, 0, 0, -1);
            }
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var i0 = y * (n + 1) + x;
                LegacyGraphics.AddTriangle(surf, i0, i0 + n + 1, i0 + 1);
                LegacyGraphics.AddTriangle(surf, i0 + 1, i0 + n + 1, i0 + n + 2);
            }
        LegacyGraphics.EntityFX(wall, 16);
        LegacyGraphics.RenderWorld();
    }

    private static void S16_LightShininessSpecular(int w, int h)
    {
        SetupCam(10, 10, 18, -6);
        LegacyGraphics.AmbientLight(20, 20, 20);
        var l = LegacyGraphics.CreateLight(1);
        LegacyGraphics.LightColor(l, 255, 255, 255);
        LegacyScene.Current.RotateEntity(l, 30, -30, 0);
        float[] shinies = [0.0f, 0.25f, 0.7f, 1.5f];
        for (var i = 0; i < 4; i++)
        {
            var s = LegacyGraphics.CreateSphere(20);
            LegacyGraphics.EntityColor(s, 100, 140, 220);
            LegacyGraphics.EntityShininess(s, shinies[i]);
            LegacyScene.Current.ScaleEntity(s, 0.8f, 0.8f, 0.8f);
            LegacyScene.Current.PositionEntity(s, -2.7f + i * 1.8f, 0, 0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S17_LightEightLights(int w, int h)
    {
        SetupCam(0, 0, 0, -4.5f);
        LegacyGraphics.AmbientLight(10, 10, 10);
        for (var i = 0; i < 8; i++)
        {
            var angle = i * MathF.PI / 4f;
            var l = LegacyGraphics.CreateLight(i % 2 == 0 ? 2 : 1);
            LegacyGraphics.LightRange(l, 4f);
            LegacyGraphics.LightColor(l, (i & 1) != 0 ? 220 : 40, (i & 2) != 0 ? 220 : 40, (i & 4) != 0 ? 220 : 40);
            if (i % 2 == 0) LegacyScene.Current.PositionEntity(l, MathF.Cos(angle) * 3f, MathF.Sin(angle) * 3f, -2f);
            else LegacyScene.Current.RotateEntity(l, 30 * MathF.Sin(angle), 45 * MathF.Cos(angle), 0);
        }
        var s = LegacyGraphics.CreateSphere(24);
        LegacyGraphics.EntityShininess(s, 0.4f);
        LegacyGraphics.RenderWorld();
    }

    private static void S18_LightCondlightEmissive(int w, int h)
    {
        SetupCam(10, 10, 10, -5);
        LegacyGraphics.AmbientLight(100, 100, 100);
        var d = LegacyGraphics.CreateLight(1);
        LegacyGraphics.LightColor(d, 0, 0, 255);
        var p = LegacyGraphics.CreateLight(2);
        LegacyGraphics.LightColor(p, 255, 160, 0);
        LegacyGraphics.LightRange(p, 5);
        LegacyScene.Current.PositionEntity(p, 0, 0, -2);
        var a = LegacyGraphics.CreateSphere(16);
        LegacyGraphics.EntityFX(a, 16384);
        LegacyScene.Current.PositionEntity(a, -1.2f, 0, 0);
        var b = LegacyGraphics.CreateSphere(16);
        var sb = LegacyGraphics.GetSurface(b, 1);
        for (var i = 0; i < LegacyGraphics.CountVertices(sb); i++)
            LegacyGraphics.VertexColor(sb, i, 20, 180, 40);
        LegacyGraphics.EntityFX(b, 32768);
        LegacyScene.Current.PositionEntity(b, 1.2f, 0, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S19_LightDegenerateNormal(int w, int h)
    {
        SetupCam(20, 20, 40, -4);
        LegacyGraphics.AmbientLight(60, 60, 60);
        var l = LegacyGraphics.CreateLight(1);
        LegacyGraphics.LightColor(l, 255, 255, 255);
        var q = MakeQuad(1.5f, 1.5f);
        var s = LegacyGraphics.GetSurface(q, 1);
        for (var i = 0; i < 4; i++) LegacyGraphics.VertexNormal(s, i, 0, 0, 0);
        LegacyGraphics.EntityColor(q, 200, 120, 80);
        LegacyGraphics.EntityFX(q, 16);
        LegacyGraphics.EntityShininess(q, 0.8f);
        LegacyGraphics.RenderWorld();
    }

    // --- D. EntityFX & Rasterizer ---
    private static void S20_FxFullbrightVsLit(int w, int h)
    {
        SetupCam(10, 10, 10, -5);
        LegacyGraphics.AmbientLight(30, 30, 30);
        var l = LegacyGraphics.CreateLight(1);
        LegacyGraphics.LightColor(l, 200, 180, 140);
        LegacyScene.Current.RotateEntity(l, 45, 45, 0);
        var a = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(a, 1);
        LegacyGraphics.EntityColor(a, 200, 60, 60);
        LegacyScene.Current.PositionEntity(a, -1.3f, 0, 0);
        LegacyScene.Current.TurnEntity(a, 20, 30, 0);
        var b = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(b, 0);
        LegacyGraphics.EntityColor(b, 200, 60, 60);
        LegacyScene.Current.PositionEntity(b, 1.3f, 0, 0);
        LegacyScene.Current.TurnEntity(b, 20, 30, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S21_FxVertexColor(int w, int h)
    {
        SetupCam(10, 10, 10, -4.5f);
        for (var i = 0; i < 2; i++)
        {
            var q = MakeQuad(1.0f, 1.0f);
            var s = LegacyGraphics.GetSurface(q, 1);
            LegacyGraphics.VertexColor(s, 0, 255, 0, 0);
            LegacyGraphics.VertexColor(s, 1, 0, 255, 0);
            LegacyGraphics.VertexColor(s, 2, 0, 0, 255);
            LegacyGraphics.VertexColor(s, 3, 255, 255, 0);
            LegacyGraphics.EntityFX(q, i == 0 ? (1 | 16) : (1 | 2 | 16));
            LegacyScene.Current.PositionEntity(q, i == 0 ? -1.2f : 1.2f, 0, 0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S22_FxFlatShading(int w, int h)
    {
        SetupCam(10, 10, 18, -5);
        LegacyGraphics.AmbientLight(20, 20, 20);
        var l = LegacyGraphics.CreateLight(1);
        LegacyScene.Current.RotateEntity(l, 30, -35, 0);
        var a = LegacyGraphics.CreateSphere(8);
        LegacyGraphics.EntityFX(a, 4);
        LegacyScene.Current.PositionEntity(a, -1.3f, 0, 0);
        var b = LegacyGraphics.CreateSphere(8);
        LegacyGraphics.EntityFX(b, 0);
        LegacyScene.Current.PositionEntity(b, 1.3f, 0, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S23_FxTwoSidedCull(int w, int h)
    {
        SetupCam(20, 20, 40, -4.5f);
        var q1 = MakeQuad(0.9f, 0.9f);
        LegacyGraphics.EntityFX(q1, 1);
        LegacyGraphics.EntityColor(q1, 255, 80, 80);
        LegacyScene.Current.PositionEntity(q1, -1.1f, 0, 0);
        LegacyScene.Current.RotateEntity(q1, 0, 180, 0);
        var q2 = MakeQuad(0.9f, 0.9f);
        LegacyGraphics.EntityFX(q2, 1 | 16);
        LegacyGraphics.EntityColor(q2, 80, 255, 80);
        LegacyScene.Current.PositionEntity(q2, 1.1f, 0, 0);
        LegacyScene.Current.RotateEntity(q2, 0, 180, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S24_FxVertexAlpha(int w, int h)
    {
        SetupCam(30, 60, 120, -4);
        var q = MakeQuad(1.5f, 1.5f);
        var s = LegacyGraphics.GetSurface(q, 1);
        LegacyGraphics.VertexColor(s, 0, 255, 100, 100, 0.1f);
        LegacyGraphics.VertexColor(s, 1, 255, 100, 100, 1.0f);
        LegacyGraphics.VertexColor(s, 2, 255, 255, 100, 1.0f);
        LegacyGraphics.VertexColor(s, 3, 255, 255, 100, 0.1f);
        LegacyGraphics.EntityFX(q, 1 | 2 | 16 | 32);
        LegacyGraphics.EntityBlend(q, 1);
        LegacyGraphics.RenderWorld();
    }

    private static void S25_FxCombinations(int w, int h)
    {
        var cam = SetupCam(20, 30, 50, -6);
        LegacyGraphics.CameraFogMode(cam, 1);
        LegacyGraphics.CameraFogColor(cam, 200, 200, 200);
        LegacyGraphics.CameraFogRange(cam, 1, 9);
        LegacyGraphics.AmbientLight(50, 50, 50);
        LegacyGraphics.CreateLight(1);
        int[] fxs = [1 | 2, 2 | 4 | 16, 1 | 32, 2 | 8 | 32];
        for (var i = 0; i < 4; i++)
        {
            var q = MakeQuad(0.8f, 0.8f);
            var s = LegacyGraphics.GetSurface(q, 1);
            LegacyGraphics.VertexColor(s, 0, 255, 50, 50, 0.3f);
            LegacyGraphics.VertexColor(s, 1, 50, 255, 50, 0.9f);
            LegacyGraphics.VertexColor(s, 2, 50, 50, 255, 0.9f);
            LegacyGraphics.VertexColor(s, 3, 255, 255, 50, 0.3f);
            LegacyGraphics.EntityFX(q, fxs[i]);
            LegacyGraphics.EntityBlend(q, i % 2 == 0 ? 1 : 0);
            LegacyScene.Current.PositionEntity(q, -2.5f + i * 1.7f, 0, 0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S26_Wireframe(int w, int h)
    {
        SetupCam(10, 14, 24, -4.5f);
        var cube = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(cube, 1);
        LegacyGraphics.EntityColor(cube, 240, 220, 60);
        LegacyScene.Current.TurnEntity(cube, 25, 35, 0);
        LegacyGraphics.WireFrame(1);
        LegacyGraphics.RenderWorld();
        LegacyGraphics.WireFrame(0);
    }

    // --- E. Entity Blends & Transparency Order ---
    private static void S27_BlendReplaceAlpha(int w, int h)
    {
        SetupCam(40, 80, 160, -5);
        for (var i = 0; i < 4; i++)
        {
            var q = MakeQuad(0.8f, 0.8f);
            LegacyGraphics.EntityFX(q, 1 | 16);
            LegacyGraphics.EntityColor(q, 255, 180, 60);
            LegacyGraphics.EntityBlend(q, 1);
            LegacyGraphics.EntityAlpha(q, 0.25f * (i + 1));
            LegacyScene.Current.PositionEntity(q, -2.4f + i * 1.6f, 0, 0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S28_BlendMultiply(int w, int h)
    {
        SetupCam(200, 220, 240, -5);
        var q = MakeQuad(1.5f, 1.5f);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityColor(q, 200, 80, 120);
        LegacyGraphics.EntityBlend(q, 2);
        LegacyGraphics.RenderWorld();
    }

    private static void S29_BlendAdditive(int w, int h)
    {
        SetupCam(20, 20, 30, -5);
        var q1 = MakeQuad(1.2f, 1.2f);
        LegacyGraphics.EntityFX(q1, 1 | 16);
        LegacyGraphics.EntityColor(q1, 180, 90, 40);
        LegacyGraphics.EntityBlend(q1, 3);
        LegacyGraphics.EntityAlpha(q1, 0.8f);
        LegacyScene.Current.PositionEntity(q1, -0.5f, 0, 0);
        var q2 = MakeQuad(1.2f, 1.2f);
        LegacyGraphics.EntityFX(q2, 1 | 16);
        LegacyGraphics.EntityColor(q2, 140, 180, 220);
        LegacyGraphics.EntityBlend(q2, 3);
        LegacyGraphics.EntityAlpha(q2, 0.9f);
        LegacyScene.Current.PositionEntity(q2, 0.5f, 0, 0.1f);
        LegacyGraphics.RenderWorld();
    }

    private static void S30_BlendAllInterleaved(int w, int h)
    {
        SetupCam(80, 90, 110, -5);
        var bg = MakeQuad(3, 3);
        LegacyGraphics.EntityFX(bg, 1 | 16);
        LegacyGraphics.EntityColor(bg, 140, 140, 180);
        LegacyScene.Current.PositionEntity(bg, 0, 0, 2);
        int[] blends = [1, 2, 3];
        for (var i = 0; i < 6; i++)
        {
            var q = MakeQuad(0.9f, 0.9f);
            LegacyGraphics.EntityFX(q, 1 | 16);
            LegacyGraphics.EntityColor(q, 220, 120 + i * 20, 80 + i * 25);
            LegacyGraphics.EntityBlend(q, blends[i % 3]);
            LegacyGraphics.EntityAlpha(q, 0.55f);
            LegacyScene.Current.PositionEntity(q, -1.0f + i * 0.4f, -0.4f + (i % 2) * 0.8f, 1.0f - i * 0.15f);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S31_TransparencyDepthOrder(int w, int h)
    {
        SetupCam(30, 30, 50, -5);
        var back = MakeQuad(1.2f, 1.2f);
        LegacyGraphics.EntityFX(back, 1 | 16);
        LegacyGraphics.EntityColor(back, 255, 0, 0);
        LegacyGraphics.EntityBlend(back, 1);
        LegacyGraphics.EntityAlpha(back, 0.5f);
        LegacyScene.Current.PositionEntity(back, -0.3f, 0, 1.5f);
        var front = MakeQuad(1.2f, 1.2f);
        LegacyGraphics.EntityFX(front, 1 | 16);
        LegacyGraphics.EntityColor(front, 0, 255, 0);
        LegacyGraphics.EntityBlend(front, 1);
        LegacyGraphics.EntityAlpha(front, 0.5f);
        LegacyScene.Current.PositionEntity(front, 0.3f, 0, 0.5f);
        var overlay = MakeQuad(0.7f, 0.7f);
        LegacyGraphics.EntityFX(overlay, 1 | 16);
        LegacyGraphics.EntityColor(overlay, 0, 100, 255);
        LegacyGraphics.EntityOrder(overlay, -1);
        LegacyScene.Current.PositionEntity(overlay, 0, 0, 2.0f);
        LegacyGraphics.RenderWorld();
    }

    private static void S32_Autofade(int w, int h)
    {
        SetupCam(20, 40, 80, -3);
        for (var i = 0; i < 4; i++)
        {
            var s = LegacyGraphics.CreateSphere(12);
            LegacyGraphics.EntityFX(s, 1);
            LegacyGraphics.EntityColor(s, 255, 200, 40);
            LegacyGraphics.EntityAutoFade(s, 4, 10);
            LegacyScene.Current.PositionEntity(s, -1.8f + i * 1.2f, 0, i * 2.3f);
        }
        LegacyGraphics.RenderWorld();
    }

    // --- F. Textures ---
    private static void TexBlendScene(int w, int h, int blend)
    {
        SetupCam(20, 20, 30, -3.5f);
        var tex = MakeGradTex(32, 1 | 2, (x, y) => Rgba(x * 8, y * 8, 200 - x * 4, 60 + y * 6));
        LegacyGraphics.TextureBlend(tex, blend);
        var q = MakeQuad(1.4f, 1.4f);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityColor(q, 180, 140, 100);
        LegacyGraphics.EntityTexture(q, tex);
        LegacyGraphics.RenderWorld();
    }

    private static void S39_TexBlendBump(int w, int h)
    {
        SetupCam(10, 10, 20, -3.5f);
        var bump = MakeGradTex(32, 1, (x, y) => Rgba(128 + (int)(MathF.Sin(x * 0.5f) * 80), 128 + (int)(MathF.Cos(y * 0.5f) * 80), 255));
        var diff = MakeCheckerTex(32, 1, Rgba(255, 220, 80), Rgba(40, 120, 240), 4);
        LegacyGraphics.TextureBlend(bump, 6);
        LegacyGraphics.TextureBlend(diff, 2);
        var q = MakeQuad(1.4f, 1.4f);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityTexture(q, bump, 0, 0);
        LegacyGraphics.EntityTexture(q, diff, 0, 1);
        LegacyGraphics.RenderWorld();
    }

    private static void S40_TexClampModes(int w, int h)
    {
        SetupCam(10, 10, 20, -6);
        int[] flags = [1, 1 | 16, 1 | 32, 1 | 16 | 32];
        for (var i = 0; i < 4; i++)
        {
            var tex = MakeGradTex(16, flags[i], (x, y) => Rgba(x * 16, y * 16, 255 - x * 12));
            var q = MakeQuad(0.85f, 0.85f, 2.5f, 2.5f);
            LegacyGraphics.EntityFX(q, 1 | 16);
            LegacyGraphics.EntityTexture(q, tex);
            LegacyScene.Current.PositionEntity(q, -2.5f + i * 1.7f, 0, 0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S41_TexAlphaAndMasked(int w, int h)
    {
        SetupCam(40, 60, 140, -5);
        var tAlpha = MakeGradTex(32, 1 | 2, (x, y) => Rgba(255, 100, 60, (x * 8) & 255));
        var tMask = MakeGradTex(32, 1 | 4, (x, y) => (x < 16 && y < 16) ? Rgba(0, 0, 0) : Rgba(60, 255, 120));
        var q1 = MakeQuad(1, 1);
        LegacyGraphics.EntityFX(q1, 1 | 16);
        LegacyGraphics.EntityTexture(q1, tAlpha);
        LegacyScene.Current.PositionEntity(q1, -1.2f, 0, 0);
        var q2 = MakeQuad(1, 1);
        LegacyGraphics.EntityFX(q2, 1 | 16);
        LegacyGraphics.EntityTexture(q2, tMask);
        LegacyScene.Current.PositionEntity(q2, 1.2f, 0, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S42_TexAlphaFromColour(int w, int h)
    {
        SetupCam(30, 80, 150, -4);
        var dir = Path.Combine(Path.GetTempPath(), "blitzcs-vk-parity-tex");
        Directory.CreateDirectory(dir);
        var bmpPath = Path.Combine(dir, "glow.bmp");
        // Save an opaque RGB 24-bit BMP via Blitz3D SaveImage
        var img = LegacyGraphics.CreateImage(32, 32);
        var ibuf = LegacyGraphics.ImageBuffer(img);
        LegacyGraphics.LockBuffer(ibuf);
        for (var y = 0; y < 32; y++)
            for (var x = 0; x < 32; x++)
            {
                var d = MathF.Sqrt((x - 15.5f) * (x - 15.5f) + (y - 15.5f) * (y - 15.5f));
                var v = (int)Math.Clamp(255 - d * 16, 0, 255);
                LegacyGraphics.WritePixelFast(x, y, unchecked((int)Rgba(v, v / 2, 0)), ibuf);
            }
        LegacyGraphics.UnlockBuffer(ibuf);
        LegacyGraphics.SaveImage(img, bmpPath);
        LegacyGraphics.FreeImage(img);

        var t1 = LegacyGraphics.LoadTexture(bmpPath, 1 | 2);
        var t2 = LegacyGraphics.LoadTexture(bmpPath, 2);
        var q1 = MakeQuad(1, 1);
        LegacyGraphics.EntityFX(q1, 1 | 16);
        LegacyGraphics.EntityTexture(q1, t1);
        LegacyScene.Current.PositionEntity(q1, -1.1f, 0, 0);
        var q2 = MakeQuad(1, 1);
        LegacyGraphics.EntityFX(q2, 1 | 16);
        LegacyGraphics.EntityTexture(q2, t2);
        LegacyScene.Current.PositionEntity(q2, 1.1f, 0, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S43_TexMipmapDistance(int w, int h)
    {
        SetupCam(10, 15, 30, -4);
        var tex = MakeCheckerTex(64, 1 | 8, Rgba(255, 255, 255), Rgba(20, 40, 180), 4);
        var q = MakeQuad(3, 10, 6, 20);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityTexture(q, tex);
        LegacyScene.Current.RotateEntity(q, 78, 0, 0);
        LegacyScene.Current.PositionEntity(q, 0, -1, 4);
        LegacyGraphics.RenderWorld();
    }

    private static void S44_TexLodBias(int w, int h)
    {
        SetupCam(10, 15, 30, -4);
        var tex = MakeCheckerTex(64, 1 | 8, Rgba(255, 80, 80), Rgba(40, 220, 255), 4);
        var q = MakeQuad(2, 6, 6, 18);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityTexture(q, tex);
        LegacyScene.Current.RotateEntity(q, 72, 0, 0);
        LegacyScene.Current.PositionEntity(q, 0, -0.5f, 3);
        LegacyGraphics.TextureLodBias(2.0f);
        LegacyGraphics.RenderWorld();
        LegacyGraphics.TextureLodBias(0.0f);
    }

    private static void S45_TexUvTransform(int w, int h)
    {
        SetupCam(10, 10, 20, -3.5f);
        var tex = MakeCheckerTex(32, 1, Rgba(255, 220, 60), Rgba(60, 120, 255), 8);
        LegacyGraphics.ScaleTexture(tex, 0.5f, 0.5f);
        LegacyGraphics.PositionTexture(tex, 0.25f, 0.1f);
        LegacyGraphics.RotateTexture(tex, 30f);
        var q = MakeQuad(1.4f, 1.4f);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityTexture(q, tex);
        LegacyGraphics.RenderWorld();
    }

    private static void S46_TexSecondUvSet(int w, int h)
    {
        SetupCam(10, 10, 20, -3.5f);
        var t0 = MakeGradTex(32, 1, (x, y) => Rgba(x * 8, 60, 60));
        var t1 = MakeGradTex(32, 1, (x, y) => Rgba(60, y * 8, 60));
        LegacyGraphics.TextureCoords(t1, 1);
        LegacyGraphics.TextureBlend(t1, 3);
        var q = MakeQuad(1.4f, 1.4f);
        var s = LegacyGraphics.GetSurface(q, 1);
        LegacyGraphics.VertexTexCoords(s, 0, 0, 1, 0, 1);
        LegacyGraphics.VertexTexCoords(s, 1, 0, 0, 0, 1);
        LegacyGraphics.VertexTexCoords(s, 2, 1, 0, 0, 1);
        LegacyGraphics.VertexTexCoords(s, 3, 1, 1, 0, 1);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityTexture(q, t0, 0, 0);
        LegacyGraphics.EntityTexture(q, t1, 0, 1);
        LegacyGraphics.RenderWorld();
    }

    // --- G. Multitexture ---
    private static void S47_Multitex2Stages(int w, int h)
    {
        SetupCam(10, 10, 10, -3.5f);
        var t0 = MakeCheckerTex(32, 1, Rgba(220, 200, 180), Rgba(120, 110, 100), 8);
        var t1 = MakeGradTex(32, 1, (x, y) => Rgba(255 - y * 6, 180, 100 + x * 4));
        LegacyGraphics.TextureBlend(t1, 2);
        var q = MakeQuad(1.4f, 1.4f);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityTexture(q, t0, 0, 0);
        LegacyGraphics.EntityTexture(q, t1, 0, 1);
        LegacyGraphics.RenderWorld();
    }

    private static void S48_Multitex4Stages(int w, int h)
    {
        SetupCam(10, 10, 10, -3.5f);
        var t0 = MakeCheckerTex(16, 1, Rgba(180, 180, 180), Rgba(90, 90, 90), 4);
        var t1 = MakeGradTex(16, 1, (x, y) => Rgba(x * 16, 40, 40));
        var t2 = MakeGradTex(16, 1, (x, y) => Rgba(20, y * 16, 40));
        var t3 = MakeGradTex(16, 1, (x, y) => Rgba(255, 255, 255, x * 16));
        LegacyGraphics.TextureBlend(t0, 2);
        LegacyGraphics.TextureBlend(t1, 3);
        LegacyGraphics.TextureBlend(t2, 5);
        LegacyGraphics.TextureBlend(t3, 1);
        var q = MakeQuad(1.4f, 1.4f);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityTexture(q, t0, 0, 0);
        LegacyGraphics.EntityTexture(q, t1, 0, 1);
        LegacyGraphics.EntityTexture(q, t2, 0, 2);
        LegacyGraphics.EntityTexture(q, t3, 0, 3);
        LegacyGraphics.RenderWorld();
    }

    private static void S49_Multitex8Stages(int w, int h)
    {
        SetupCam(10, 10, 10, -3.5f);
        var q = MakeQuad(1.4f, 1.4f);
        LegacyGraphics.EntityFX(q, 1 | 16);
        int[] blends = [2, 3, 2, 3, 5, 2, 3, 1];
        for (var i = 0; i < 8; i++)
        {
            var t = MakeGradTex(16, 1 | 2, (x, y) =>
                Rgba(((x + i * 2) * 16) & 255, ((y + i * 3) * 16) & 255, (i * 32) & 255, i == 7 ? 128 : 255));
            LegacyGraphics.TextureBlend(t, blends[i]);
            LegacyGraphics.EntityTexture(q, t, 0, i);
        }
        LegacyGraphics.RenderWorld();
    }

    // --- H. Sphere Maps & Cube Maps ---
    private static void S50_SphereMap(int w, int h)
    {
        SetupCam(10, 10, 20, -4);
        var env = MakeGradTex(32, 1 | 64, (x, y) => Rgba(x * 8, y * 8, 255 - x * 6));
        var s = LegacyGraphics.CreateSphere(20);
        LegacyGraphics.EntityFX(s, 1);
        LegacyGraphics.EntityTexture(s, env);
        LegacyGraphics.RenderWorld();
    }

    private static int MakeColoredCubeMap(int size, int mode)
    {
        var cube = LegacyGraphics.CreateTexture(size, size, 1 | 128);
        uint[] colors =
        [
            Rgba(255, 0, 0),
            Rgba(0, 255, 0),
            Rgba(0, 0, 255),
            Rgba(255, 255, 0),
            Rgba(255, 0, 255),
            Rgba(0, 255, 255),
        ];
        for (var face = 0; face < 6; face++)
        {
            LegacyGraphics.SetCubeFace(cube, face);
            var buf = LegacyGraphics.TextureBuffer(cube);
            LegacyGraphics.LockBuffer(buf);
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    LegacyGraphics.WritePixelFast(x, y, unchecked((int)colors[face]), buf);
            LegacyGraphics.UnlockBuffer(buf);
        }
        LegacyGraphics.SetCubeMode(cube, mode);
        return cube;
    }

    private static void CubeMapScene(int w, int h, int mode)
    {
        SetupCam(10, 10, 20, -4);
        var cube = MakeColoredCubeMap(16, mode);
        var s = LegacyGraphics.CreateSphere(20);
        LegacyGraphics.EntityFX(s, 1);
        LegacyGraphics.EntityTexture(s, cube);
        LegacyScene.Current.TurnEntity(s, 20, 35, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S54_CubeMapCameraSpace(int w, int h)
    {
        SetupCam(10, 10, 20, -5);
        int[] modes = [5, 6, 7];
        for (var i = 0; i < 3; i++)
        {
            var cube = MakeColoredCubeMap(16, modes[i]);
            var s = LegacyGraphics.CreateSphere(16);
            LegacyGraphics.EntityFX(s, 1);
            LegacyGraphics.EntityTexture(s, cube);
            LegacyScene.Current.ScaleEntity(s, 0.75f, 0.75f, 0.75f);
            LegacyScene.Current.PositionEntity(s, -1.8f + i * 1.8f, 0, 0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S55_CubeMapFaceUpdate(int w, int h)
    {
        SetupCam(10, 10, 20, -4);
        var cube = MakeColoredCubeMap(16, 2);
        var s = LegacyGraphics.CreateSphere(20);
        LegacyGraphics.EntityFX(s, 1);
        LegacyGraphics.EntityTexture(s, cube);
        LegacyGraphics.RenderWorld();
        // Now update face 4 (+Z) dynamically and re-render
        LegacyGraphics.SetCubeFace(cube, 4);
        var buf = LegacyGraphics.TextureBuffer(cube);
        LegacyGraphics.LockBuffer(buf);
        for (var y = 0; y < 16; y++)
            for (var x = 0; x < 16; x++)
                LegacyGraphics.WritePixelFast(x, y, unchecked((int)Rgba(x * 16, y * 16, 255)), buf);
        LegacyGraphics.UnlockBuffer(buf);
        LegacyGraphics.RenderWorld();
    }

    // --- I. Sprites, Terrain, Mirrors, Dynamic Meshes ---
    private static void S56_SpritesViewModes(int w, int h)
    {
        SetupCam(15, 25, 40, -6);
        var tex = MakeCheckerTex(16, 1 | 2, Rgba(255, 220, 80, 220), Rgba(60, 140, 255, 160), 4);
        for (var m = 1; m <= 4; m++)
        {
            var sp = LegacyGraphics.CreateSprite();
            LegacyGraphics.EntityTexture(sp, tex);
            LegacyGraphics.SpriteViewMode(sp, m);
            LegacyGraphics.RotateSprite(sp, m * 20f);
            LegacyGraphics.ScaleSprite(sp, 0.8f, 0.6f);
            LegacyScene.Current.PositionEntity(sp, -2.6f + (m - 1) * 1.7f, 0, 0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S57_SpriteHandles(int w, int h)
    {
        SetupCam(20, 20, 40, -5);
        var tex = MakeGradTex(32, 1 | 2, (x, y) => Rgba(255, x * 8, y * 8, 220));
        var sp = LegacyGraphics.CreateSprite();
        LegacyGraphics.EntityTexture(sp, tex);
        LegacyGraphics.HandleSprite(sp, -0.5f, 0.5f);
        LegacyGraphics.EntityAlpha(sp, 0.8f);
        LegacyGraphics.EntityColor(sp, 220, 255, 200);
        LegacyGraphics.RenderWorld();
    }

    private static void S58_TerrainBasic(int w, int h)
    {
        var cam = SetupCam(60, 100, 160, -10);
        LegacyScene.Current.PositionEntity(cam, 16, 10, -4);
        LegacyScene.Current.RotateEntity(cam, 25, 0, 0);
        LegacyGraphics.AmbientLight(60, 60, 60);
        var l = LegacyGraphics.CreateLight(1);
        LegacyScene.Current.RotateEntity(l, 40, 30, 0);
        var t = LegacyGraphics.CreateTerrain(32);
        for (var z = 0; z <= 32; z++)
            for (var x = 0; x <= 32; x++)
                LegacyGraphics.ModifyTerrain(t, x, z, 0.5f + 0.4f * MathF.Sin(x * 0.4f) * MathF.Cos(z * 0.4f));
        var tex = MakeCheckerTex(32, 1, Rgba(80, 180, 80), Rgba(120, 100, 70), 8);
        LegacyGraphics.EntityTexture(t, tex);
        LegacyScene.Current.ScaleEntity(t, 1, 6, 1);
        LegacyGraphics.RenderWorld();
    }

    private static void S59_MirrorReflection(int w, int h)
    {
        var cam = SetupCam(20, 30, 50, -6);
        LegacyScene.Current.PositionEntity(cam, 0, 2.5f, -6);
        LegacyScene.Current.RotateEntity(cam, 20, 0, 0);
        LegacyGraphics.AmbientLight(50, 50, 50);
        var l = LegacyGraphics.CreateLight(1);
        LegacyScene.Current.RotateEntity(l, 35, 30, 0);
        var mirror = LegacyGraphics.CreateMirror();
        _ = mirror;
        var floor = LegacyGraphics.CreatePlane();
        LegacyGraphics.EntityColor(floor, 140, 170, 210);
        LegacyGraphics.EntityAlpha(floor, 0.5f);
        var cube = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityColor(cube, 240, 80, 60);
        LegacyScene.Current.PositionEntity(cube, 0, 1.5f, 0);
        LegacyScene.Current.TurnEntity(cube, 15, 35, 10);
        LegacyGraphics.RenderWorld();
    }

    private static void S60_DynamicMeshStreaming(int w, int h)
    {
        SetupCam(10, 10, 20, -4);
        var q = MakeQuad(1.2f, 1.2f);
        var s = LegacyGraphics.GetSurface(q, 1);
        LegacyGraphics.EntityFX(q, 1 | 2 | 16);
        for (var f = 0; f < 8; f++)
        {
            LegacyGraphics.VertexColor(s, 0, f * 30, 255 - f * 20, 100);
            LegacyGraphics.VertexColor(s, 1, 255, f * 30, 50);
            LegacyGraphics.VertexColor(s, 2, 50, 255, f * 30);
            LegacyGraphics.VertexColor(s, 3, 255 - f * 30, 80, 255);
            LegacyGraphics.VertexCoords(s, 0, -1.2f - f * 0.05f, 1.2f, 0);
            LegacyGraphics.RenderWorld();
            LegacyGraphics.Flip(0);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S61_PartialMeshUpdate(int w, int h)
    {
        SetupCam(10, 10, 20, -4);
        var q = MakeQuad(1.2f, 1.2f);
        var s = LegacyGraphics.GetSurface(q, 1);
        LegacyGraphics.EntityFX(q, 1 | 2 | 16);
        var temp = new List<int>();
        for (var f = 0; f < 6; f++)
        {
            LegacyGraphics.VertexColor(s, 0, 40 + f * 35, 220, 80);
            LegacyGraphics.VertexCoords(s, 1, 1.0f + f * 0.05f, 1.2f, 0);
            var extra = LegacyGraphics.CreateCube();
            LegacyScene.Current.PositionEntity(extra, -2 + f * 0.4f, 0, 2);
            temp.Add(extra);
            LegacyGraphics.RenderWorld();
            LegacyGraphics.Flip(0);
        }
        foreach (var e in temp) LegacyGraphics.FreeEntity(e);
        LegacyGraphics.RenderWorld();
    }

    // --- J. 2D Drawing, Buffers, Fonts, Render Targets, MSAA ---
    private static void S62_LockBufferWritePixelFast(int w, int h)
    {
        var back = LegacyGraphics.BackBuffer();
        LegacyGraphics.LockBuffer(back);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                LegacyGraphics.WritePixelFast(x, y, unchecked((int)Rgba((x * 2) & 255, (y * 2) & 255, ((x ^ y) * 2) & 255)), back);
        LegacyGraphics.UnlockBuffer(back);
    }

    private static void S63_CopyRectAndSelfCopy(int w, int h)
    {
        var back = LegacyGraphics.BackBuffer();
        LegacyGraphics.ClsColor(20, 40, 80);
        LegacyGraphics.Cls();
        var img = LegacyGraphics.CreateImage(48, 48);
        var ib = LegacyGraphics.ImageBuffer(img);
        LegacyGraphics.LockBuffer(ib);
        for (var y = 0; y < 48; y++)
            for (var x = 0; x < 48; x++)
                LegacyGraphics.WritePixelFast(x, y, unchecked((int)Rgba(x * 5, y * 5, 200)), ib);
        LegacyGraphics.UnlockBuffer(ib);
        LegacyGraphics.CopyRect(4, 4, 40, 40, 8, 8, ib, back);
        // Overlapping self-copy on backbuffer
        LegacyGraphics.CopyRect(8, 8, 40, 40, 24, 24, back, back);
    }

    private static void S64_DrawImageClipViewport(int w, int h)
    {
        LegacyGraphics.ClsColor(15, 20, 35);
        LegacyGraphics.Cls();
        var img = LegacyGraphics.CreateImage(32, 32);
        var ib = LegacyGraphics.ImageBuffer(img);
        LegacyGraphics.LockBuffer(ib);
        for (var y = 0; y < 32; y++)
            for (var x = 0; x < 32; x++)
                LegacyGraphics.WritePixelFast(x, y, unchecked((int)Rgba((x * 8) & 255, (y * 8) & 255, 180)), ib);
        LegacyGraphics.UnlockBuffer(ib);
        LegacyGraphics.Viewport(16, 16, w - 32, h - 32);
        LegacyGraphics.TileImage(img, 8, 8);
        LegacyGraphics.DrawImageRect(img, 40, 40, 8, 8, 16, 16);
        LegacyGraphics.Viewport(0, 0, w, h);
    }

    private static void S65_FontsText2D(int w, int h)
    {
        LegacyGraphics.ClsColor(12, 16, 28);
        LegacyGraphics.Cls();
        var font = LegacyGraphics.LoadFont("Arial", 16, 0, 0, 0);
        LegacyGraphics.SetFont(font);
        LegacyGraphics.Color(255, 255, 255);
        LegacyGraphics.Text(8, 12, "BlitzCS");
        LegacyGraphics.Color(255, 180, 60);
        LegacyGraphics.Text(w / 2, h / 2, "OK", 1, 1);
    }

    private static void S66_RenderTargetDepthAndNoDepth(int w, int h)
    {
        var cam = SetupCam(10, 20, 40, -4);
        var near = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(near, 1);
        LegacyGraphics.EntityColor(near, 255, 40, 40);
        LegacyScene.Current.PositionEntity(near, 0, 0, 0);
        var far = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(far, 1);
        LegacyGraphics.EntityColor(far, 40, 255, 80);
        LegacyScene.Current.PositionEntity(far, 0, 0, 3);

        var rtDepth = LegacyGraphics.CreateTexture(w, h, 1 | 4096 | 8192);
        LegacyGraphics.SetBuffer(LegacyGraphics.TextureBuffer(rtDepth));
        LegacyGraphics.RenderWorld();

        var rtColor = LegacyGraphics.CreateTexture(w, h, 1 | 4096);
        LegacyGraphics.SetBuffer(LegacyGraphics.TextureBuffer(rtColor));
        LegacyGraphics.RenderWorld();

        var back = LegacyGraphics.BackBuffer();
        LegacyGraphics.SetBuffer(back);
        LegacyGraphics.CopyRect(0, 0, w / 2, h, 0, 0, LegacyGraphics.TextureBuffer(rtDepth), back);
        LegacyGraphics.CopyRect(w / 2, 0, w - w / 2, h, w / 2, 0, LegacyGraphics.TextureBuffer(rtColor), back);
    }

    private static void S67_FrontBufferCopy(int w, int h)
    {
        SetupCam(40, 120, 200, -4);
        var cube = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(cube, 1);
        LegacyGraphics.EntityColor(cube, 240, 200, 60);
        LegacyScene.Current.TurnEntity(cube, 20, 30, 0);
        LegacyGraphics.RenderWorld();
        LegacyGraphics.Flip(0);
        var fb = LegacyGraphics.FrontBuffer();
        var back = LegacyGraphics.BackBuffer();
        LegacyGraphics.CopyRect(0, 0, w, h, 0, 0, fb, back);
    }

    private static void S68_AntialiasMsaa(int w, int h)
    {
        SetupCam(16, 20, 32, -4);
        LegacyGraphics.AntiAlias(1);
        var cube = LegacyGraphics.CreateCube();
        LegacyGraphics.EntityFX(cube, 1);
        LegacyGraphics.EntityColor(cube, 240, 90, 60);
        LegacyScene.Current.TurnEntity(cube, 22, 35, 12);
        LegacyGraphics.RenderWorld();
        LegacyGraphics.Color(255, 255, 255);
        LegacyGraphics.Rect(8, 8, 24, 16, 1);
        LegacyGraphics.AntiAlias(0);
    }

    // --- K. SCP:CB Red-Dots & Smoke-Room Reproducers ---
    private static void S69_ScpcbRedDotMipmapAlpha(int w, int h)
    {
        SetupCam(20, 25, 35, -5);
        // High-contrast 1-px red/transparent/dark pattern with mipmaps (flag 1|2|8 and 1|4|8)
        var t1 = MakeGradTex(64, 1 | 2 | 8, (x, y) =>
            ((x == 32 && y == 32) || ((x & 15) == 0 && (y & 15) == 0)) ? Rgba(255, 0, 0, 255) :
            ((x + y) % 8 == 0) ? Rgba(20, 20, 20, 255) : Rgba(255, 0, 0, 0));
        var t2 = MakeGradTex(64, 1 | 4 | 8, (x, y) =>
            ((x & 7) == 0 && (y & 7) == 0) ? Rgba(255, 0, 0, 255) : Rgba(0, 0, 0, 255));
        var q1 = MakeQuad(1.2f, 4.0f, 3, 10);
        LegacyGraphics.EntityFX(q1, 1 | 16);
        LegacyGraphics.EntityTexture(q1, t1);
        LegacyScene.Current.PositionEntity(q1, -1.2f, -0.5f, 3);
        LegacyScene.Current.RotateEntity(q1, 65, 0, 0);
        var q2 = MakeQuad(1.2f, 4.0f, 3, 10);
        LegacyGraphics.EntityFX(q2, 1 | 16);
        LegacyGraphics.EntityTexture(q2, t2);
        LegacyScene.Current.PositionEntity(q2, 1.2f, -0.5f, 3);
        LegacyScene.Current.RotateEntity(q2, 65, 0, 0);
        LegacyGraphics.RenderWorld();
    }

    private static void S70_ScpcbRedDotSubrectUpload(int w, int h)
    {
        SetupCam(20, 20, 30, -4);
        var tex = MakeCheckerTex(64, 1 | 8, Rgba(60, 60, 60), Rgba(100, 100, 100), 8);
        var q = MakeQuad(1.6f, 1.6f);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityTexture(q, tex);
        LegacyGraphics.RenderWorld();
        // Repeated small subrect updates to a mipmapped texture
        var buf = LegacyGraphics.TextureBuffer(tex);
        LegacyGraphics.LockBuffer(buf);
        for (var i = 0; i < 4; i++)
            for (var y = i * 16; y < i * 16 + 8; y++)
                for (var x = i * 16; x < i * 16 + 8; x++)
                    LegacyGraphics.WritePixelFast(x, y, unchecked((int)Rgba(40 + i * 50, 180 - i * 30, 220)), buf);
        LegacyGraphics.UnlockBuffer(buf);
        LegacyGraphics.RenderWorld();
    }

    private static void S71_ScpcbSmokeParticlesOrder(int w, int h)
    {
        var cam = SetupCam(18, 22, 28, -8);
        LegacyGraphics.CameraFogMode(cam, 1);
        LegacyGraphics.CameraFogColor(cam, 24, 28, 34);
        LegacyGraphics.CameraFogRange(cam, 2, 18);
        var smokeTex = MakeGradTex(32, 1 | 2 | 8, (x, y) =>
        {
            var dx = (x + 0.5f) / 32f * 2 - 1;
            var dy = (y + 0.5f) / 32f * 2 - 1;
            var d = MathF.Sqrt(dx * dx + dy * dy);
            var a = (int)Math.Clamp((1 - d) * 255, 0, 255);
            var v = 160 + (int)(Math.Clamp(1 - d, 0, 1) * 80);
            return Rgba(v, v, v, a);
        });
        for (var i = 0; i < 64; i++)
        {
            var pivot = LegacyScene.Current.CreatePivot();
            var sp = LegacyGraphics.CreateSprite(pivot);
            LegacyGraphics.EntityTexture(sp, smokeTex);
            LegacyGraphics.EntityBlend(sp, i % 5 == 0 ? 3 : 1);
            LegacyGraphics.EntityAlpha(sp, 0.15f + (i % 7) * 0.08f);
            LegacyGraphics.RotateSprite(sp, i * 17f);
            LegacyGraphics.ScaleSprite(sp, 0.8f + (i % 4) * 0.3f, 0.8f + (i % 4) * 0.3f);
            LegacyScene.Current.PositionEntity(pivot, ((i * 7) % 11 - 5) * 0.6f, ((i * 5) % 9 - 4) * 0.5f, (i % 8) * 0.6f - 2f);
        }
        LegacyGraphics.RenderWorld();
    }

    private static void S72_ScpcbAlphaColorEdges(int w, int h)
    {
        SetupCam(20, 40, 60, -4);
        // Bright red surrounded by alpha=0 black, alpha=0 white, and alpha=0 red, sampled with clamp & wrap + mipmap
        var t = MakeGradTex(16, 1 | 2 | 8 | 16 | 32, (x, y) =>
        {
            if (x >= 6 && x <= 9 && y >= 6 && y <= 9) return Rgba(255, 0, 0, 255);
            if (y < 8) return Rgba(0, 0, 0, 0);
            return Rgba(255, 255, 255, 0);
        });
        var q = MakeQuad(1.5f, 1.5f, 1.2f, 1.2f);
        LegacyGraphics.EntityFX(q, 1 | 16);
        LegacyGraphics.EntityTexture(q, t);
        LegacyGraphics.EntityBlend(q, 1);
        LegacyGraphics.RenderWorld();
    }
}
