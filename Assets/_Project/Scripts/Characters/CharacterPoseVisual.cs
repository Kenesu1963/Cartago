using UnityEngine;

/// <summary>
/// Stand-in poses for characters that have no animations yet (static models and placeholders).
///   Crouch: the active character is squashed vertically.
///   Slide:  the active character leans back and drops close to the ground.
///   Ceiling: the active character lies flat just under the ceiling, facing it, head first.
///
/// It only changes the transform of the active character object (Edo, Narvaez...), never the
/// model inside it. When a character gets a real rig and animations, switch this component
/// off and let the Animator do the work.
///
/// SETUP: add this component to the Player. It finds everything else on its own.
/// </summary>
[DisallowMultipleComponent]
public class CharacterPoseVisual : MonoBehaviour
{
    [Header("References (auto-found if empty)")]
    [SerializeField] private PlayerController player;
    [SerializeField] private PlayerCharacterRoster roster;

    [Header("Crouch")]
    [Tooltip("How much the character is squashed vertically when crouched (1 = not at all).")]
    [SerializeField, Range(0.3f, 1f)] private float crouchScaleY = 0.65f;
    [Tooltip("Slight widening while crouched so the squash does not look thin.")]
    [SerializeField, Range(1f, 1.3f)] private float crouchScaleXZ = 1.06f;

    [Header("Slide")]
    [Tooltip("How far the character leans back while sliding (degrees).")]
    [SerializeField, Range(0f, 90f)] private float slideTilt = 70f;
    [Tooltip("Height of the point the body tilts around (about the hips), in meters.")]
    [SerializeField] private float tiltPivotHeight = 0.9f;
    [Tooltip("How high that point sits above the ground while sliding, in meters.")]
    [SerializeField] private float slideBodyHeight = 0.3f;

    [Header("Ceiling crawl")]
    [Tooltip("Height of the body's middle above the feet while on a ceiling. Higher = closer to the ceiling.")]
    [SerializeField] private float ceilingBodyHeight = 1.7f;

    private CharacterController body;
    private Vector3[] restPositions;
    private Quaternion[] restRotations;
    private Vector3[] restScales;

    private void Awake()
    {
        if (player == null) player = GetComponent<PlayerController>();
        if (roster == null) roster = GetComponent<PlayerCharacterRoster>();
        body = GetComponent<CharacterController>();
    }

    private void Start()
    {
        CaptureRestPoses();
    }

    private void OnDisable()
    {
        RestoreRestPoses();
    }

    private void LateUpdate()
    {
        if (player == null || roster == null || restPositions == null) return;

        int index = roster.ActiveIndex;
        if (index < 0 || index >= restPositions.Length) return;

        GameObject character = roster.Characters[index];
        if (character == null) return;

        float crouch = player.CrouchBlend;
        float slide = player.SlideBlend;
        float pureCrouch = crouch * (1f - slide); // crouch squash fades out as the slide tilt takes over

        float scaleY = Mathf.Lerp(1f, crouchScaleY, pureCrouch);
        float scaleXZ = Mathf.Lerp(1f, crouchScaleXZ, pureCrouch);

        // Lean back (negative X rotation) around the hips, then move the body down (slide) or up (ceiling).
        float ceiling = player.CeilingBlend;
        Quaternion tilt = Quaternion.Euler(-slideTilt * slide - 90f * ceiling, 0f, 0f);
        // All heights are measured from the feet. The object's origin may be in the middle of the body.
        float feet = body != null ? body.center.y - body.height * 0.5f : 0f;
        Vector3 pivot = new Vector3(0f, feet + tiltPivotHeight, 0f);
        float lift = (ceilingBodyHeight - tiltPivotHeight) * ceiling - (tiltPivotHeight - slideBodyHeight) * slide;
        lift += feet * (1f - scaleY); // squash toward the feet, not the origin
        Vector3 offset = (pivot - tilt * pivot) + Vector3.up * lift;

        Transform t = character.transform;
        t.localScale = Vector3.Scale(restScales[index], new Vector3(scaleXZ, scaleY, scaleXZ));
        t.localRotation = restRotations[index] * tilt;
        t.localPosition = restPositions[index] + offset;
    }

    private void CaptureRestPoses()
    {
        if (roster == null) return;

        int count = roster.Characters.Count;
        restPositions = new Vector3[count];
        restRotations = new Quaternion[count];
        restScales = new Vector3[count];

        for (int i = 0; i < count; i++)
        {
            GameObject character = roster.Characters[i];
            if (character == null) continue;

            Transform t = character.transform;
            restPositions[i] = t.localPosition;
            restRotations[i] = t.localRotation;
            restScales[i] = t.localScale;
        }
    }

    private void RestoreRestPoses()
    {
        if (roster == null || restPositions == null) return;

        for (int i = 0; i < restPositions.Length && i < roster.Characters.Count; i++)
        {
            GameObject character = roster.Characters[i];
            if (character == null) continue;

            Transform t = character.transform;
            t.localPosition = restPositions[i];
            t.localRotation = restRotations[i];
            t.localScale = restScales[i];
        }
    }
}