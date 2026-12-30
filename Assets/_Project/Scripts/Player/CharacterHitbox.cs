using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

/// <summary>
/// A cylinder-shaped hitbox for the player, used for hit detection (weapons, abilities, enemies).
///
/// Unity has no cylinder collider, so this uses a convex MeshCollider built from Unity's
/// cylinder mesh. It is a trigger, so it never blocks movement: walking and world collision
/// still come from the CharacterController (which Unity only allows to be a capsule).
///
/// It is created as a child object called "Hitbox" and sized to match the CharacterController
/// (radius, height and center). It does not touch the character meshes in any way.
///
/// SETUP: add this component to the Player. The child is created automatically
/// (or right-click the component header > "Create Cylinder Hitbox").
/// After changing the CharacterController size, use "Fit Hitbox To Controller".
///
/// For future hit detection, raycasts need QueryTriggerInteraction.Collide to see this hitbox.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CharacterController))]
public class CharacterHitbox : MonoBehaviour
{
    private const string HitboxName = "Hitbox";

    [SerializeField] private Transform hitbox;

    private CharacterController controller;

    /// <summary>The hitbox collider (a trigger).</summary>
    public Collider HitboxCollider { get; private set; }

    private void Awake()
    {
        CreateHitbox(); // reuses the existing child if it is already there
        HitboxCollider = hitbox.GetComponent<Collider>();
    }

    // Called by the editor when the component is added (or Reset is chosen).
    // Delayed so the hierarchy is not changed in the middle of adding the component.
    private void Reset()
    {
#if UNITY_EDITOR
        EditorApplication.delayCall += () =>
        {
            if (this != null) CreateHitbox();
        };
#endif
    }

    [ContextMenu("Create Cylinder Hitbox")]
    public void CreateHitbox()
    {
        if (hitbox == null)
            hitbox = transform.Find(HitboxName);

        if (hitbox == null)
        {
            hitbox = Build();
#if UNITY_EDITOR
            if (!Application.isPlaying)
                Undo.RegisterCreatedObjectUndo(hitbox.gameObject, "Create hitbox");
#endif
        }

        Fit();

#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            EditorUtility.SetDirty(this);
            EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }
#endif
    }

    /// <summary>Resizes the cylinder to match the CharacterController.</summary>
    [ContextMenu("Fit Hitbox To Controller")]
    public void Fit()
    {
        if (hitbox == null) return;
        if (controller == null) controller = GetComponent<CharacterController>();

        // Unity's built-in cylinder mesh is 1 m wide and 2 m tall, centered on its pivot.
        float diameter = controller.radius * 2f;
        hitbox.localPosition = controller.center;
        hitbox.localRotation = Quaternion.identity;
        hitbox.localScale = new Vector3(diameter, controller.height * 0.5f, diameter);
    }

    private Transform Build()
    {
        var hitboxObject = new GameObject(HitboxName);
        hitboxObject.transform.SetParent(transform, false);

        var meshCollider = hitboxObject.AddComponent<MeshCollider>();
        meshCollider.sharedMesh = GetCylinderMesh();
        meshCollider.convex = true;     // must be set after the mesh; triggers need convex colliders
        meshCollider.isTrigger = true;  // never blocks the CharacterController

        // A kinematic Rigidbody lets the hitbox follow the player properly and report triggers.
        var body = hitboxObject.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;

        return hitboxObject.transform;
    }

    private static Mesh GetCylinderMesh()
    {
        // Borrow the mesh from a temporary primitive, then throw the primitive away.
        GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Mesh mesh = temp.GetComponent<MeshFilter>().sharedMesh;

        if (Application.isPlaying) Destroy(temp);
        else DestroyImmediate(temp);

        return mesh;
    }
}