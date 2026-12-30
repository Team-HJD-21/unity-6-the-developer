using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

[InitializeOnLoad]
internal static class UrpLight2DReloadGuard
{
    private static readonly List<Light2D> RegisteredLights =
        typeof(Light2D).Assembly.GetType("UnityEngine.Rendering.Universal.Light2DManager")
            ?.GetProperty("lights", BindingFlags.Public | BindingFlags.Static)
            ?.GetValue(null) as List<Light2D>;
    private static readonly Predicate<Light2D> IsDestroyed = light => !light;

    static UrpLight2DReloadGuard()
    {
        if (RegisteredLights == null) return;
        EditorApplication.delayCall += RemoveDestroyedLights;
        RenderPipelineManager.beginContextRendering += BeforeRendering;
    }

    private static void BeforeRendering(ScriptableRenderContext context, List<Camera> cameras)
    {
        RemoveDestroyedLights();
    }

    private static void RemoveDestroyedLights()
    {
        RegisteredLights.RemoveAll(IsDestroyed); // URP 17.3 can retain destroyed lights after an Editor reload.
    }
}
