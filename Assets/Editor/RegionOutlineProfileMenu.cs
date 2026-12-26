using System.IO;
using Map;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

internal static class RegionOutlineProfileMenu
{
    private const string MenuPath = "Tools/The Developer/Region Outlines/Open Profile for Current Map";

    [MenuItem(MenuPath, true)]
    private static bool CanOpen() =>
        !EditorApplication.isPlayingOrWillChangePlaymode &&
        RegionOutlineSettings.SceneProfileKey(SceneManager.GetActiveScene()) != null;

    [MenuItem(MenuPath)]
    private static void Open()
    {
        if (!CanOpen()) return;
        string key = RegionOutlineSettings.SceneProfileKey(SceneManager.GetActiveScene());
        string assetPath = "Assets/Resources/" + key + ".asset";
        var profile = AssetDatabase.LoadAssetAtPath<RegionOutlineSettings>(assetPath);
        if (!profile)
        {
            string directory = Path.GetDirectoryName(assetPath).Replace('\\', '/');
            EnsureFolder(directory);
            var defaults = AssetDatabase.LoadAssetAtPath<RegionOutlineSettings>("Assets/Resources/RegionOutlineSettings.asset");
            profile = defaults ? Object.Instantiate(defaults) : ScriptableObject.CreateInstance<RegionOutlineSettings>();
            profile.name = SceneManager.GetActiveScene().name + " Region Outline Profile";
            AssetDatabase.CreateAsset(profile, assetPath);
        }
        Selection.activeObject = profile;
        EditorGUIUtility.PingObject(profile);
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
