using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class WaterFlowSurfacePreviewTests
{
    [Test]
    public void QueuedPreviewIsSafeAfterSceneCloses()
    {
        for (int i = 0; i < 3; i++)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            EditorApplication.CallbackFunction queued;
            WaterFlowSurface surface;
            try
            {
                var go = new GameObject("Water preview");
                SceneManager.MoveGameObjectToScene(go, scene);
                surface = go.AddComponent<WaterFlowSurface>();
                surface.enabled = false;
                surface.enabled = true;
                queued = EditorApplication.update.GetInvocationList()
                    .OfType<EditorApplication.CallbackFunction>()
                    .Single(callback => ReferenceEquals(callback.Target, surface)); // 해제 전에 이미 수집된 콜백을 재현한다.
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }

            Assert.That(surface == null, Is.True);
            Assert.That(EditorApplication.update?.GetInvocationList().Any(callback => ReferenceEquals(callback.Target, surface)) ?? false, Is.False);
            Assert.DoesNotThrow(() => queued());
        }
    }
}
