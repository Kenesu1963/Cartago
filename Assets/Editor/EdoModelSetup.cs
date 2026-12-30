using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Sets up the Edo character: his model, his texture and his web swing.
///
/// IMPORTANT: this file must live inside a folder named "Editor"
/// (for example Assets/Editor/EdoModelSetup.cs).
///
/// BEFORE USING: drag these two files into your project, for example into
/// Assets/_Project/Art/Characters/Edo/, and wait for them to import:
///     edgardobasemodel2.fbx     (the model)
///     Edo_BaseColor.jpg         (its texture, taken out of the FBX)
///
/// Menu:
///   Tools > Project Setup > Apply Edo Model        places the model, applies the texture, adds the web swing
///   Tools > Project Setup > Add Web Swing To Edo   only adds the web swing ability to Edo
///   Tools > Project Setup > Flip Edo Model 180     turns the model around if it faces the camera
///
/// What "Apply" does:
///   - removes Edo's placeholder capsule and facing marker (and any earlier "Model" child)
///   - adds the model inside a child called "Model", scaled to 2 m tall, centered, feet on the ground
///   - creates a material from Edo_BaseColor.jpg and puts it on the model (ignores the material inside
///     the FBX, which has full-white emission that washes the texture out)
///   - adds WebSwingAbility to Edo
/// Only Edo is touched. The other four characters keep their placeholders and have no web.
/// </summary>
public static class EdoModelSetup
{
    private const string CharacterName = "Edo";
    private const string ModelFileName = "edgardobasemodel2";
    private const string TextureName = "Edo_BaseColor";
    private const string MaterialName = "Edo_Material";
    private const string WrapperName = "Model";
    private const float TargetHeight = 2f;

    private static readonly string[] ReplacedChildren = { "Placeholder Body", "Placeholder Facing Marker", WrapperName };

    // -------------------------------------------------------------------- Menu

    [MenuItem("Tools/Project Setup/Apply Edo Model")]
    public static void ApplyModel()
    {
        Transform slot = FindEdoSlot();
        if (slot == null) return;

        GameObject modelAsset = FindModelAsset();
        if (modelAsset == null)
        {
            Debug.LogError("[Edo Model] Could not find '" + ModelFileName + ".fbx' in the project. " +
                           "Drag the file into Assets/_Project/Art/Characters/Edo/ first, wait for it to import, then run this again.");
            return;
        }

        // The file has no skeleton or animations, so there is nothing to import on that side.
        string assetPath = AssetDatabase.GetAssetPath(modelAsset);
        if (AssetImporter.GetAtPath(assetPath) is ModelImporter importer &&
            (importer.importAnimation || importer.animationType != ModelImporterAnimationType.None))
        {
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.SaveAndReimport();
            modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        }

        // Remove the placeholders and any earlier model.
        for (int i = slot.childCount - 1; i >= 0; i--)
        {
            Transform child = slot.GetChild(i);
            if (System.Array.IndexOf(ReplacedChildren, child.name) >= 0)
                Undo.DestroyObjectImmediate(child.gameObject);
        }

        // Wrapper, so the size and position fix never touches the imported model itself.
        var wrapper = new GameObject(WrapperName);
        Undo.RegisterCreatedObjectUndo(wrapper, "Apply Edo model");
        wrapper.transform.SetParent(slot, false);

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, wrapper.transform);
        if (instance == null)
        {
            Debug.LogError("[Edo Model] Could not place the model in the scene.");
            return;
        }

        // Scale to the target height.
        if (!TryGetBounds(wrapper.transform, out Bounds bounds) || bounds.size.y < 0.0001f)
        {
            Debug.LogError("[Edo Model] The model has no visible mesh, so it could not be sized.");
            return;
        }

        float importedHeight = bounds.size.y;
        float scale = TargetHeight / importedHeight;
        wrapper.transform.localScale = Vector3.one * scale;

        // Center on the character and put the feet on the ground.
        TryGetBounds(wrapper.transform, out bounds);
        Vector3 origin = slot.position;
        wrapper.transform.position += new Vector3(origin.x - bounds.center.x, origin.y - bounds.min.y, origin.z - bounds.center.z);

        bool textured = ApplyTexture(wrapper.transform);
        EnsureWebSwing(slot);

        EditorUtility.SetDirty(wrapper);
        EditorSceneManager.MarkSceneDirty(slot.gameObject.scene);
        Selection.activeGameObject = wrapper;

        Debug.Log($"[Edo Model] Applied. Imported height was {importedHeight:0.00} m, scaled by {scale:0.000} to {TargetHeight:0.0} m. " +
                  (textured ? "Texture applied. " : "TEXTURE MISSING (see the warning above). ") +
                  "Press Play and check which way he faces: if you see his face from the back camera, run Tools > Project Setup > Flip Edo Model 180. " +
                  "Save the scene (Ctrl+S).");
    }

    [MenuItem("Tools/Project Setup/Add Web Swing To Edo")]
    public static void AddWebSwing()
    {
        Transform slot = FindEdoSlot();
        if (slot == null) return;

        EnsureWebSwing(slot);
        EditorSceneManager.MarkSceneDirty(slot.gameObject.scene);
        Debug.Log("[Edo Model] Edo has the web swing. Only Edo has it. Save the scene (Ctrl+S).");
    }

    [MenuItem("Tools/Project Setup/Flip Edo Model 180")]
    public static void FlipModel()
    {
        Transform slot = FindEdoSlot();
        if (slot == null) return;

        Transform wrapper = slot.Find(WrapperName);
        if (wrapper == null)
        {
            Debug.LogError("[Edo Model] Edo has no 'Model' child yet. Run Tools > Project Setup > Apply Edo Model first.");
            return;
        }

        Undo.RecordObject(wrapper, "Flip Edo model");
        wrapper.RotateAround(slot.position, Vector3.up, 180f);

        EditorUtility.SetDirty(wrapper);
        EditorSceneManager.MarkSceneDirty(slot.gameObject.scene);
        Debug.Log("[Edo Model] Turned the model 180 degrees.");
    }

    // --------------------------------------------------------------- Texture

    /// <summary>Builds a material from Edo_BaseColor and puts it on every renderer under the root.</summary>
    private static bool ApplyTexture(Transform root)
    {
        string[] guids = AssetDatabase.FindAssets(TextureName + " t:Texture2D");
        if (guids.Length == 0)
        {
            Debug.LogWarning("[Edo Model] Could not find the texture '" + TextureName + "'. " +
                             "Drag Edo_BaseColor.jpg into your project (next to the model), wait for it to import, and run Apply Edo Model again.");
            return false;
        }

        string texturePath = AssetDatabase.GUIDToAssetPath(guids[0]);
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);

        string folder = Path.GetDirectoryName(texturePath).Replace('\\', '/');
        string materialPath = folder + "/" + MaterialName + ".mat";

        Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");

            material = new Material(shader) { name = MaterialName };
            AssetDatabase.CreateAsset(material, materialPath);
        }

        material.mainTexture = texture;
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.15f); // the texture has no gloss map, keep it matte
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);

        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();

        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            Undo.RecordObject(renderer, "Apply Edo material");

            var materials = new Material[Mathf.Max(1, renderer.sharedMaterials.Length)];
            for (int i = 0; i < materials.Length; i++)
                materials[i] = material;

            renderer.sharedMaterials = materials;
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
        }
        return true;
    }

    // --------------------------------------------------------------- Web swing

    private static void EnsureWebSwing(Transform slot)
    {
        if (slot.GetComponent<WebSwingAbility>() != null) return;

        Undo.AddComponent<WebSwingAbility>(slot.gameObject);
        Debug.Log("[Edo Model] Added WebSwingAbility to Edo.");
    }

    // ----------------------------------------------------------------- Helpers

    private static Transform FindEdoSlot()
    {
        PlayerCharacterRoster roster = Object.FindFirstObjectByType<PlayerCharacterRoster>();
        if (roster == null)
        {
            Debug.LogError("[Edo Model] No PlayerCharacterRoster found in the open scene. Open the scene with your Player first.");
            return null;
        }

        Transform slot = roster.transform.Find(CharacterName);
        if (slot == null)
        {
            Debug.LogError("[Edo Model] The Player has no child called '" + CharacterName + "'. " +
                           "Right-click the PlayerCharacterRoster header > Create Character Children.");
        }
        return slot;
    }

    private static GameObject FindModelAsset()
    {
        string[] guids = AssetDatabase.FindAssets(ModelFileName + " t:Model");
        if (guids.Length == 0)
            guids = AssetDatabase.FindAssets(ModelFileName + " t:GameObject");

        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase))
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }
        return null;
    }

    /// <summary>World-space bounds from the meshes themselves (works even if the object is inactive).</summary>
    private static bool TryGetBounds(Transform root, out Bounds bounds)
    {
        bounds = new Bounds();
        bool found = false;

        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            found = AddMesh(filter.sharedMesh, filter.transform, ref bounds, found);

        foreach (SkinnedMeshRenderer skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            found = AddMesh(skinned.sharedMesh, skinned.transform, ref bounds, found);

        return found;
    }

    private static bool AddMesh(Mesh mesh, Transform owner, ref Bounds bounds, bool hasBounds)
    {
        if (mesh == null) return hasBounds;

        Vector3 c = mesh.bounds.center;
        Vector3 e = mesh.bounds.extents;

        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = c + new Vector3(
                (i & 1) == 0 ? -e.x : e.x,
                (i & 2) == 0 ? -e.y : e.y,
                (i & 4) == 0 ? -e.z : e.z);

            Vector3 world = owner.TransformPoint(corner);

            if (!hasBounds)
            {
                bounds = new Bounds(world, Vector3.zero);
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(world);
            }
        }
        return hasBounds;
    }
}