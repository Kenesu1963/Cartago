using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// One-click setup for the character stats.
///
/// IMPORTANT: this file must live inside a folder named "Editor"
/// (for example Assets/Editor/CharacterDataSetup.cs).
///
/// Menu: Tools > Project Setup > Create Character Data
///
/// What it does:
///   1. Creates one CharacterData asset per character in
///      Assets/_Project/Data/Characters/[Name]/[Name]_Data.asset
///   2. If existing assets have different colors or jump counts than the defaults below,
///      asks whether to update them (weights and jump heights are never touched).
///   3. Assigns all five to the PlayerCharacterRoster found in the open scene.
///
/// Safe to run again at any time.
///
/// Defaults
///   Character   Color    Weight   Jumps
///   Edo         blue       4      2 (double jump)
///   Narvaez     red        6      1
///   Santiago    yellow     2      3 (triple jump)
///   Wyatt       green     10      1
///   Jaider      purple     8      1
/// Weight order, floats down slowest to drops fastest:
///   Santiago (2) < Edo (4) < Narvaez (6) < Jaider (8) < Wyatt (10)
/// </summary>
public static class CharacterDataSetup
{
    private const string DataRoot = "Assets/_Project/Data/Characters";

    private readonly struct Spec
    {
        public readonly string Id;
        public readonly float Weight;
        public readonly Color32 Color;
        public readonly int MaxJumps;

        public Spec(string id, float weight, Color32 color, int maxJumps)
        {
            Id = id;
            Weight = weight;
            Color = color;
            MaxJumps = maxJumps;
        }
    }

    // Same order as PlayerCharacterRoster.CharacterNames.
    private static readonly Spec[] Specs =
    {
        new Spec("Edo",      4f,  new Color32( 59, 130, 246, 255), 2), // blue
        new Spec("Narvaez",  6f,  new Color32(239,  68,  68, 255), 1), // red
        new Spec("Santiago", 2f,  new Color32(250, 204,  21, 255), 3), // yellow
        new Spec("Wyatt",   10f,  new Color32( 34, 197,  94, 255), 1), // green
        new Spec("Jaider",   8f,  new Color32(168,  85, 247, 255), 1), // purple
    };

    [MenuItem("Tools/Project Setup/Create Character Data")]
    public static void CreateCharacterData()
    {
        var assets = new List<CharacterData>();
        var outdated = new List<KeyValuePair<CharacterData, Spec>>();
        int created = 0;

        foreach (Spec spec in Specs)
        {
            string folder = $"{DataRoot}/{spec.Id}";
            EnsureFolder(folder);

            string path = $"{folder}/{spec.Id}_Data.asset";
            CharacterData asset = AssetDatabase.LoadAssetAtPath<CharacterData>(path);

            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<CharacterData>();
                AssetDatabase.CreateAsset(asset, path);

                var serialized = new SerializedObject(asset);
                serialized.FindProperty("characterId").stringValue = spec.Id;
                serialized.FindProperty("displayName").stringValue = spec.Id;
                serialized.FindProperty("weight").floatValue = spec.Weight;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                ApplyColorAndJumps(asset, spec);
                created++;
            }
            else if (!MatchesColorAndJumps(asset, spec))
            {
                outdated.Add(new KeyValuePair<CharacterData, Spec>(asset, spec));
            }

            assets.Add(asset);
        }

        // Existing assets with older colors / jump counts: ask before changing them.
        int updated = 0;
        if (outdated.Count > 0)
        {
            var names = new List<string>();
            foreach (var pair in outdated) names.Add(pair.Value.Id);

            bool update = EditorUtility.DisplayDialog(
                "Update existing characters?",
                "These characters have different colors or jump counts than the new defaults:\n\n" +
                string.Join(", ", names) + "\n\n" +
                "Defaults: Edo blue + double jump, Santiago yellow + triple jump, " +
                "Wyatt green, Narvaez red, Jaider purple.\n\n" +
                "Weights and jump heights will NOT be changed.",
                "Update", "Keep mine");

            if (update)
            {
                foreach (var pair in outdated)
                {
                    ApplyColorAndJumps(pair.Key, pair.Value);
                    updated++;
                }
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string summary = $"[Character Data] Created {created}, updated {updated} asset(s) in {DataRoot}.";

        // Hook them up to the roster in the open scene.
        PlayerCharacterRoster roster = Object.FindFirstObjectByType<PlayerCharacterRoster>();
        if (roster != null)
        {
            var rosterObject = new SerializedObject(roster);
            SerializedProperty list = rosterObject.FindProperty("characterData");

            list.arraySize = assets.Count;
            for (int i = 0; i < assets.Count; i++)
                list.GetArrayElementAtIndex(i).objectReferenceValue = assets[i];

            rosterObject.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(roster.gameObject.scene);

            Debug.Log(summary + " Assigned to the PlayerCharacterRoster on '" + roster.name + "'. Save the scene (Ctrl+S).");
        }
        else
        {
            Debug.LogWarning(summary + " No PlayerCharacterRoster found in the open scene, so nothing was assigned. " +
                             "Open the scene with your Player and run this menu again.");
        }

        Object folderAsset = AssetDatabase.LoadAssetAtPath<Object>(DataRoot);
        if (folderAsset != null)
            EditorGUIUtility.PingObject(folderAsset);
    }

    // ----------------------------------------------------------------- Helpers

    private static bool MatchesColorAndJumps(CharacterData asset, Spec spec)
    {
        Color32 current = asset.AccentColor;
        bool sameColor = current.r == spec.Color.r
                      && current.g == spec.Color.g
                      && current.b == spec.Color.b;

        return sameColor && asset.MaxJumps == spec.MaxJumps;
    }

    private static void ApplyColorAndJumps(CharacterData asset, Spec spec)
    {
        var serialized = new SerializedObject(asset);
        serialized.FindProperty("accentColor").colorValue = spec.Color;
        serialized.FindProperty("maxJumps").intValue = spec.MaxJumps;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        EditorUtility.SetDirty(asset);
    }

    /// <summary>Creates the folder and any missing parents.</summary>
    private static void EnsureFolder(string fullPath)
    {
        if (AssetDatabase.IsValidFolder(fullPath)) return;

        string parent = Path.GetDirectoryName(fullPath).Replace('\\', '/');
        string folderName = Path.GetFileName(fullPath);

        if (!AssetDatabase.IsValidFolder(parent))
            EnsureFolder(parent);

        AssetDatabase.CreateFolder(parent, folderName);
    }
}