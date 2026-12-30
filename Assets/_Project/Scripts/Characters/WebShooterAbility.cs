using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Edo's Web Shooter. Right click (left trigger) shoots an anchor at the crosshair.
/// Anchors stick where they hit, and a web stretches between them.
/// F (X on gamepad) finishes the current web, so the next shot starts a new one.
/// </summary>
[DefaultExecutionOrder(-10)]
public class WebShooterAbility : CharacterAbility
{
    [Header("Shooting")]
    [SerializeField, Range(5f, 100f)] private float range = 30f;
    [Tooltip("How fast an anchor flies (m/s).")]
    [SerializeField] private float shotSpeed = 70f;
    [SerializeField] private LayerMask attachMask = ~0;
    [Tooltip("Where the thread leaves the body (x = right, y = up, z = forward).")]
    [SerializeField] private Vector3 handOffset = new Vector3(0.25f, 1.35f, 0.3f);

    [Header("Web")]
    [Tooltip("The web finishes by itself at this many anchors.")]
    [SerializeField, Range(3, 16)] private int maxAnchors = 8;
    [Tooltip("The oldest web disappears after this many.")]
    [SerializeField] private int maxWebs = 5;
    [SerializeField] private int minSpokes = 8;
    [Tooltip("Meters between rings.")]
    [SerializeField] private float ringSpacing = 0.3f;
    [SerializeField] private float threadWidth = 0.02f;
    [SerializeField] private Color silkColor = new Color(0.93f, 0.95f, 1f, 0.9f);

    private class Web
    {
        public GameObject root;
        public Mesh mesh;
        public MeshRenderer renderer;
        public LineRenderer strand; // shown while there are not enough anchors for a surface
        public readonly List<Vector3> anchors = new List<Vector3>();
    }

    private readonly List<Web> webs = new List<Web>();
    private readonly List<Vector3> shape = new List<Vector3>();
    private readonly RaycastHit[] hits = new RaycastHit[32];
    private Web current;

    private PlayerController player;
    private PlayerInputHandler input;
    private Camera aimCamera;
    private Material webMaterial;
    private Material lineMaterial;
    private MaterialPropertyBlock block;

    private bool shooting;
    private bool shotHits;
    private Vector3 shotStart;
    private Vector3 shotTarget;
    private float shotProgress;

    protected override string DefaultName => "Web Shooter";

    private Vector3 Hand => player.transform.TransformPoint(handOffset);

    private void Awake()
    {
        player = GetComponentInParent<PlayerController>();
        input = GetComponentInParent<PlayerInputHandler>();
        aimCamera = Camera.main;

        Shader webShader = Resources.Load<Shader>("Shaders/SpiderWeb");
        if (player == null || input == null || aimCamera == null || webShader == null)
        {
            Debug.LogError("WebShooterAbility: needs the Player, a MainCamera and Resources/Shaders/SpiderWeb.shader.", this);
            enabled = false;
            return;
        }

        webMaterial = new Material(webShader);
        lineMaterial = new Material(Shader.Find("Sprites/Default"));
        block = new MaterialPropertyBlock();
    }

    private void OnEnable()
    {
        if (player != null) player.ClaimAimButton(this);
    }

    private void OnDisable()
    {
        if (player != null) player.ReleaseAimButton(this);
        shooting = false;
        Finish(); // finished webs stay in the world
    }

    private void OnDestroy()
    {
        foreach (Web web in webs) Remove(web);
        webs.Clear();
        if (webMaterial != null) Destroy(webMaterial);
        if (lineMaterial != null) Destroy(lineMaterial);
    }

    private void Update()
    {
        if (player == null || input == null) return;

        if (!shooting)
        {
            if (input.F.WasPressedThisFrame()) Finish();
            if (input.Aim.WasPressedThisFrame()) Shoot();
        }
        else
        {
            float distance = Mathf.Max(0.1f, Vector3.Distance(shotStart, shotTarget));
            shotProgress = Mathf.MoveTowards(shotProgress, 1f, shotSpeed * Time.deltaTime / distance);

            if (shotProgress >= 1f)
            {
                shooting = false;
                if (shotHits) current.anchors.Add(shotTarget);
            }
        }

        Redraw();

        if (current != null && current.anchors.Count >= maxAnchors) Finish();
    }

    private void Shoot()
    {
        Ray ray = aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        Vector3 hand = Hand;
        float reach = Vector3.Distance(ray.origin, hand) + range;

        // What is under the crosshair?
        Vector3 aimPoint = Nearest(ray, reach, out RaycastHit aimed) ? aimed.point : ray.GetPoint(reach);

        // The shot leaves the hand, so it sticks to the first thing in its way.
        Vector3 direction = (aimPoint - hand).normalized;
        float length = Mathf.Min(range, Vector3.Distance(hand, aimPoint) + 0.2f);
        shotHits = Nearest(new Ray(hand, direction), length, out RaycastHit hit);

        shotStart = hand;
        shotTarget = shotHits ? hit.point + hit.normal * 0.02f : hand + direction * range;
        shotProgress = 0f;
        shooting = true;

        if (current == null) current = CreateWeb();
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

    private void Finish()
    {
        if (current == null || current.root == null) return; // root is gone when the scene unloads

        shooting = false;
        if (current.anchors.Count < 2)
        {
            webs.Remove(current);
            Remove(current);
        }
        else
        {
            Draw(current, current.anchors);
        }
        current = null;
    }

    private void Redraw()
    {
        if (current == null) return;

        shape.Clear();
        shape.AddRange(current.anchors);

        // The flying end stretches the web as it goes. With a single anchor, a thread runs to the hand.
        if (shooting) shape.Add(Vector3.Lerp(shotStart, shotTarget, shotProgress));
        else if (shape.Count == 1) shape.Add(Hand);

        Draw(current, shape);
    }

    private void Draw(Web web, List<Vector3> points)
    {
        bool surface = SpiderWebMesh.Build(web.mesh, points, minSpokes, out float radius);
        web.renderer.enabled = surface;
        web.strand.enabled = !surface && points.Count >= 2;

        if (surface)
        {
            web.renderer.GetPropertyBlock(block);
            block.SetColor("_Color", silkColor);
            block.SetFloat("_Width", threadWidth);
            block.SetFloat("_Rings", Mathf.Max(2, Mathf.RoundToInt(radius / Mathf.Max(0.05f, ringSpacing))));
            web.renderer.SetPropertyBlock(block);
        }
        else if (web.strand.enabled)
        {
            web.strand.positionCount = points.Count;
            for (int i = 0; i < points.Count; i++) web.strand.SetPosition(i, points[i]);
        }
    }

    private Web CreateWeb()
    {
        var web = new Web { root = new GameObject("Spider Web"), mesh = new Mesh() };

        web.root.AddComponent<MeshFilter>().sharedMesh = web.mesh;
        web.renderer = web.root.AddComponent<MeshRenderer>();
        web.renderer.sharedMaterial = webMaterial;
        web.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        web.strand = web.root.AddComponent<LineRenderer>();
        web.strand.sharedMaterial = lineMaterial;
        web.strand.startWidth = web.strand.endWidth = threadWidth;
        web.strand.startColor = web.strand.endColor = silkColor;
        web.strand.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        web.strand.enabled = false;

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