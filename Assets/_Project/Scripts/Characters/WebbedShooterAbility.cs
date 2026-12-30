using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Edo's Webbed Shooter. Right click (left trigger) fires every anchor at once, spread around the crosshair.
/// The anchors are invisible projectiles: you only see the web they stretch between them as they fly.
/// Each one sticks where it hits. Ones that hit nothing drop off at full range.
/// </summary>
[DefaultExecutionOrder(-10)]
public class WebbedShooterAbility : CharacterAbility
{
    [Header("Shot")]
    [SerializeField, Range(3, 16)] private int anchorCount = 8;
    [Tooltip("How wide the anchors spread around the crosshair (degrees from the center).")]
    [SerializeField, Range(2f, 45f)] private float spreadAngle = 12f;
    [Tooltip("Random variation in the spread, so no two webs are the same (0 = perfectly round).")]
    [SerializeField, Range(0f, 0.5f)] private float irregularity = 0.2f;
    [SerializeField, Range(5f, 100f)] private float range = 30f;
    [Tooltip("How fast the anchors fly (m/s). Lower lets you watch the web open.")]
    [SerializeField] private float shotSpeed = 35f;
    [SerializeField] private float cooldown = 0.4f;
    [SerializeField] private LayerMask attachMask = ~0;
    [Tooltip("Where the anchors leave the body (x = right, y = up, z = forward).")]
    [SerializeField] private Vector3 handOffset = new Vector3(0.25f, 1.35f, 0.3f);

    [Header("Web")]
    [Tooltip("The oldest web disappears after this many.")]
    [SerializeField] private int maxWebs = 5;
    [Tooltip("Meters between rings.")]
    [SerializeField] private float ringSpacing = 0.3f;
    [SerializeField] private float threadWidth = 0.02f;
    [SerializeField] private Color silkColor = new Color(0.93f, 0.95f, 1f, 0.9f);

    private struct Anchor
    {
        public Vector3 target;
        public float length; // meters from the hand to the target
        public bool sticks;
    }

    private class Web
    {
        public GameObject root;
        public Mesh mesh;
        public MeshRenderer renderer;
        public Vector3 origin;
        public float travelled;
        public readonly List<Anchor> anchors = new List<Anchor>();
    }

    private readonly List<Web> webs = new List<Web>();
    private readonly List<Vector3> points = new List<Vector3>();
    private readonly RaycastHit[] hits = new RaycastHit[32];
    private Web flying;
    private float cooldownTimer;

    private PlayerController player;
    private PlayerInputHandler input;
    private Camera aimCamera;
    private Material material;
    private MaterialPropertyBlock block;

    protected override string DefaultName => "Webbed Shooter";
    public override bool IsBusy => flying != null;

    private void Awake()
    {
        player = GetComponentInParent<PlayerController>();
        input = GetComponentInParent<PlayerInputHandler>();
        aimCamera = Camera.main;

        Shader shader = Resources.Load<Shader>("Shaders/SpiderWeb");
        if (player == null || input == null || aimCamera == null || shader == null)
        {
            Debug.LogError("WebbedShooterAbility: needs the Player, a MainCamera and Resources/Shaders/SpiderWeb.shader.", this);
            enabled = false;
            return;
        }

        material = new Material(shader);
        block = new MaterialPropertyBlock();
    }

    private void OnEnable()
    {
        if (player != null) player.ClaimAimButton(this);
    }

    private void OnDisable()
    {
        if (player != null) player.ReleaseAimButton(this);

        // Switching character mid-flight: the web lands at once.
        if (flying != null && flying.root != null) Advance(float.MaxValue);
        flying = null;
    }

    private void OnDestroy()
    {
        foreach (Web web in webs) Remove(web);
        webs.Clear();
        if (material != null) Destroy(material);
    }

    private void Update()
    {
        if (player == null || input == null) return;

        cooldownTimer -= Time.deltaTime;

        if (flying == null && cooldownTimer <= 0f && input.Aim.WasPressedThisFrame())
            Shoot();

        if (flying != null)
            Advance(shotSpeed * Time.deltaTime);
    }

    private void Shoot()
    {
        Ray ray = aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        Vector3 hand = player.transform.TransformPoint(handOffset);
        float reach = Vector3.Distance(ray.origin, hand) + range;

        Vector3 aimPoint = Nearest(ray, reach, out RaycastHit aimed) ? aimed.point : ray.GetPoint(reach);
        Quaternion toAim = Quaternion.LookRotation(aimPoint - hand);

        Web web = CreateWeb();
        web.origin = hand;

        for (int i = 0; i < anchorCount; i++)
        {
            float around = (i + Random.Range(-irregularity, irregularity)) * 360f / anchorCount;
            float outward = spreadAngle * (1f + Random.Range(-irregularity, irregularity));
            Vector3 direction = toAim * Quaternion.Euler(0f, 0f, around) * Quaternion.Euler(outward, 0f, 0f) * Vector3.forward;

            var anchor = new Anchor();
            anchor.sticks = Nearest(new Ray(hand, direction), range, out RaycastHit hit);
            anchor.target = anchor.sticks ? hit.point + hit.normal * 0.02f : hand + direction * range;
            anchor.length = Vector3.Distance(hand, anchor.target);
            web.anchors.Add(anchor);
        }

        flying = web;
        cooldownTimer = cooldown;
    }

    /// <summary>Moves the invisible projectiles forward and rebuilds the web between them.</summary>
    private void Advance(float step)
    {
        Web web = flying;
        web.travelled += Mathf.Min(step, range);

        bool moving = false;
        points.Clear();

        for (int i = web.anchors.Count - 1; i >= 0; i--)
        {
            Anchor anchor = web.anchors[i];
            bool arrived = web.travelled >= anchor.length;

            if (arrived && !anchor.sticks) // hit nothing: this end drops off
            {
                web.anchors.RemoveAt(i);
                continue;
            }

            moving |= !arrived;
            float progress = arrived ? 1f : web.travelled / anchor.length;
            points.Add(Vector3.Lerp(web.origin, anchor.target, progress));
        }

        web.renderer.enabled = SpiderWebMesh.Build(web.mesh, points, 8, out float radius);
        if (web.renderer.enabled)
        {
            block.SetColor("_Color", silkColor);
            block.SetFloat("_Width", threadWidth);
            block.SetFloat("_Rings", Mathf.Max(2, Mathf.RoundToInt(radius / Mathf.Max(0.05f, ringSpacing))));
            web.renderer.SetPropertyBlock(block);
        }

        if (moving) return;

        flying = null;
        if (!web.renderer.enabled) // fewer than 3 anchors stuck: no web
        {
            webs.Remove(web);
            Remove(web);
        }
    }

    private bool Nearest(Ray ray, float distance, out RaycastHit nearest)
    {
        nearest = default;
        float best = float.MaxValue;
        int count = Physics.RaycastNonAlloc(ray, hits, distance, attachMask, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            if (hits[i].distance >= best || hits[i].collider.transform.IsChildOf(player.transform)) continue;
            best = hits[i].distance;
            nearest = hits[i];
        }
        return best < float.MaxValue;
    }

    private Web CreateWeb()
    {
        var web = new Web { root = new GameObject("Spider Web (shot)"), mesh = new Mesh() };

        web.root.AddComponent<MeshFilter>().sharedMesh = web.mesh;
        web.renderer = web.root.AddComponent<MeshRenderer>();
        web.renderer.sharedMaterial = material;
        web.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        web.renderer.enabled = false;

        webs.Add(web);
        while (webs.Count > Mathf.Max(1, maxWebs))
        {
            Remove(webs[0]);
            webs.RemoveAt(0);
        }
        return web;
    }

    private static void Remove(Web web)
    {
        if (web.mesh != null) Destroy(web.mesh);
        if (web.root != null) Destroy(web.root);
    }
}