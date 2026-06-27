using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor utility to turn the selected enemy GameObject in the scene into a reusable prefab,
/// keeping the original instance in the scene (now connected to the new prefab asset).
/// </summary>
public static class EnemyPrefabTool
{
    private const string PrefabFolder = "Assets/Prefabs";

    [MenuItem("Tools/Enemies/Create Prefab From Selection")]
    public static void CreatePrefabFromSelection()
    {
        GameObject selected = Selection.activeGameObject;
        if (selected == null)
        {
            EditorUtility.DisplayDialog(
                "Create Enemy Prefab",
                "Select the enemy GameObject in the Hierarchy first.",
                "OK");
            return;
        }

        if (PrefabUtility.IsPartOfPrefabAsset(selected))
        {
            EditorUtility.DisplayDialog(
                "Create Enemy Prefab",
                "The selection is already a prefab asset. Select the scene instance instead.",
                "OK");
            return;
        }

        if (!AssetDatabase.IsValidFolder(PrefabFolder))
        {
            AssetDatabase.CreateFolder("Assets", "Prefabs");
        }

        string path = AssetDatabase.GenerateUniqueAssetPath($"{PrefabFolder}/{selected.name}.prefab");

        // SaveAsPrefabAssetAndConnect keeps the scene object and links it to the new asset,
        // so the original stays in the scene as a prefab instance.
        GameObject prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(
            selected, path, InteractionMode.UserAction, out bool success);

        if (success && prefab != null)
        {
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created prefab at {path} and kept '{selected.name}' in the scene.", prefab);
        }
        else
        {
            Debug.LogError($"Failed to create prefab from '{selected.name}'.", selected);
        }
    }

    [MenuItem("Tools/Enemies/Create Prefab From Selection", true)]
    private static bool ValidateCreatePrefabFromSelection()
    {
        return Selection.activeGameObject != null;
    }
}
