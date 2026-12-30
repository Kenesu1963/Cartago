using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Creates the project folder structure from the Tools menu.
///
/// IMPORTANT: this file must live inside a folder named "Editor"
/// (for example Assets/Editor/ProjectFolderCreator.cs).
///
/// Menu:
///   Tools > Project Setup > Create Core Folders      (what you need now)
///   Tools > Project Setup > Create Future Folders    (abilities, skill trees, quests... create when you need them)
///
/// Safe to run as many times as you like: folders that already exist are skipped.
/// </summary>
public static class ProjectFolderCreator
{
    private const string Root = "Assets/_Project";

    // Keep in sync with PlayerCharacterRoster.CharacterNames.
    private static readonly string[] CharacterNames = { "Edo", "Narvaez", "Santiago", "Wyatt", "Jaider" };

    // ------------------------------------------------------------------- Menu

    [MenuItem("Tools/Project Setup/Create Core Folders")]
    public static void CreateCoreFolders()
    {
        CreateAll(CoreFolders(), "Core folders");
    }

    [MenuItem("Tools/Project Setup/Create Future Folders")]
    public static void CreateFutureFolders()
    {
        CreateAll(FutureFolders(), "Future folders");
    }

    // ---------------------------------------------------------------- Folder lists

    private static IEnumerable<string> CoreFolders()
    {
        // Per-character folders
        foreach (string character in CharacterNames)
        {
            yield return Project($"Art/Characters/{character}");
            yield return Project($"Data/Characters/{character}");
        }

        // Art
        yield return Project("Art/Environment");
        yield return Project("Art/UI");
        yield return Project("Art/VFX");

        // Animation
        yield return Project("Animation");

        // Audio
        yield return Project("Audio/Music");
        yield return Project("Audio/SFX");
        yield return Project("Audio/Voice");

        // Data
        yield return Project("Data/Abilities/Shared");

        // Prefabs
        yield return Project("Prefabs/Player");
        yield return Project("Prefabs/Enemies");
        yield return Project("Prefabs/Environment");
        yield return Project("Prefabs/UI");
        yield return Project("Prefabs/VFX");

        // Scenes
        yield return Project("Scenes/Sandbox");
        yield return Project("Scenes/Menus");
        yield return Project("Scenes/World");

        // Scripts
        yield return Project("Scripts/Player");
        yield return Project("Scripts/Characters");
        yield return Project("Scripts/Camera");
        yield return Project("Scripts/Core");

        // Settings
        yield return Project("Settings");

        // Downloaded packs and assets that are not yours
        yield return "Assets/ThirdParty";
    }

    private static IEnumerable<string> FutureFolders()
    {
        yield return Project("Data/Quests");
        yield return Project("Data/Items");

        yield return Project("Scripts/Abilities");
        yield return Project("Scripts/SkillTrees");
        yield return Project("Scripts/Enemies");
        yield return Project("Scripts/World");
        yield return Project("Scripts/UI");
    }

    // ---------------------------------------------------------------- Helpers

    private static string Project(string relativePath)
    {
        return $"{Root}/{relativePath}";
    }

    private static void CreateAll(IEnumerable<string> folders, string label)
    {
        int created = 0;
        foreach (string folder in folders)
            created += EnsureFolder(folder);

        AssetDatabase.Refresh();

        if (created == 0)
            Debug.Log($"[Project Setup] {label}: everything already exists, nothing to do.");
        else
            Debug.Log($"[Project Setup] {label}: created {created} folder(s).");

        Object root = AssetDatabase.LoadAssetAtPath<Object>(Root);
        if (root != null)
            EditorGUIUtility.PingObject(root);
    }

    /// <summary>Creates the folder and any missing parents. Returns how many folders were created.</summary>
    private static int EnsureFolder(string fullPath)
    {
        if (AssetDatabase.IsValidFolder(fullPath))
            return 0;

        string parent = Path.GetDirectoryName(fullPath).Replace('\\', '/');
        string folderName = Path.GetFileName(fullPath);

        int created = 0;
        if (!AssetDatabase.IsValidFolder(parent))
            created += EnsureFolder(parent);

        AssetDatabase.CreateFolder(parent, folderName);
        return created + 1;
    }
}
