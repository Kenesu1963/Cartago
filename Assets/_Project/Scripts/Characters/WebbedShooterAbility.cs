using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Edo's Webbed Shooter. Tap right click (left trigger) for a regular web, or hold up to 3 seconds for a wider one.
/// Anchors stick to what is around the crosshair and the silk settles between them (see SpiderSilk).
/// A tap throws blind: each anchor finds its own hold in flight. Holding shows where they will hook.
/// </summary>
[DefaultExecutionOrder(-10)]
public class WebbedShooterAbility : CharacterAbility
{
    [Header("Shot")]
    [SerializeField, Range(6, 16)] private int anchorCount = 8;
    [Tooltip("Web radius for a tap (m).")]
    [SerializeField] private float tapRadius = 1.8f;
    [Tooltip("Web radius when fully charged (m). The web never grows past this.")]
    [SerializeField] private float chargedRadius = 4f;
    [Tooltip("Seconds of holding to reach the full size.")]
    [SerializeField] private float maxChargeTime = 3f;
    [Tooltip("An anchor farther than this from the web's center does not attach (m).")]
    [SerializeField] private float maxAnchorReach = 7f;
    [SerializeField, Range(5f, 150f)] private float range = 100f;
    [Tooltip("How fast the web flies (m/s).")]
    [SerializeField] private float shotSpeed = 55f;
    [SerializeField] private float cooldown = 0.25f;
    [Tooltip("A press this close to the end of the cooldown still counts (seconds).")]
    [SerializeField] private float pressBuffer = 0.2f;
    [SerializeField] private LayerMask attachMask = ~0;
    [Tooltip("Where the anchors leave the body (x = right, y = up, z = forward).")]
    [SerializeField] private Vector3 handOffset = new Vector3(0.25f, 1.35f, 0.3f);

    [Header("Web")]
    [Tooltip("The oldest web disappears after this many.")]
    [SerializeField] private int maxWebs = 5;
    [SerializeField] private float threadWidth = 0.02f;
    [SerializeField] private Color silkColor = new Color(0.93f, 0.95f, 1f, 0.9f);

    private class Web
    {
        public GameObject root;
        public Mesh mesh;
        public MeshRenderer renderer;
        public readonly SpiderSilk silk = new SpiderSilk();
    }

    private readonly List<Web> webs = new List<Web>();
    private readonly RaycastHit[] hits = new RaycastHit[32];
    // Where the anchors would hook, shown while charging.
    private readonly List<Vector3> previewPoints = new List<Vector3>();
    private readonly List<Vector3> previewNormals = new List<Vector3>();
    private readonly List<float> previewAngles = new List<float>();
    private bool previewHolds;
    private float bufferTimer;
    private float cooldownTimer;
    private bool charging;
    private float chargeTime;

    private PlayerController player;
    private PlayerInputHandler input;
    private Camera aimCamera;
    private Material material;

    protected override string DefaultName => "Webbed Shooter";
    public override bool IsBusy => charging;

    private float Charge => Mathf.InverseLerp(0.2f, maxChargeTime, chargeTime); // under 0.2 s counts as a tap

    private void Awake()
    {
        player = GetComponentInParent<PlayerController>();
        input = GetComponentInParent<PlayerInputHandler>();
        aimCamera = Camera.main;

        Shader shader = Shader.Find("Sprites/Default");
        if (player == null || input == null || aimCamera == null || shader == null)
        {
            Debug.LogError("WebbedShooterAbility: needs the Player, a MainCamera and the Sprites/Default shader.", this);
            enabled = false;
            return;
        }

        material = new Material(shader);
    }

    private void OnEnable()
    {
        if (player != null) player.ClaimAimButton(this);
    }

    private void OnDisable()
    {
        if (player != null) player.ReleaseAimButton(this);

        charging = false;
        bufferTimer = 0f;

        // Put away mid-shot: webs still moving settle at once, so none is left hanging in the air.
        foreach (Web web in webs.ToArray())
        {
            if (web.silk.Done || web.root == null || player == null) continue; // root is gone when the scene unloads
            web.silk.Finish(web.mesh, Probe);
            if (!web.silk.Attached) { webs.Remove(web); Remove(web); }
        }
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
        bufferTimer -= Time.deltaTime;

        if (Time.timeScale <= 0f) // a menu opened: don't fire
        {
            charging = false;
            bufferTimer = 0f;
            return;
        }

        if (input.Aim.WasPressedThisFrame()) bufferTimer = pressBuffer;

        if (!charging && cooldownTimer <= 0f && bufferTimer > 0f)
        {
            bufferTimer = 0f;
            charging = true;
            chargeTime = 0f;
        }

        if (charging)
        {
            chargeTime = Mathf.Min(chargeTime + Time.deltaTime, maxChargeTime);
            if (!input.Aim.IsPressed())
            {
                charging = false;
                Shoot(Radius);
            }
            else if (Charge > 0f) Preview();
        }

        // Every web keeps moving until it settles; you don't have to wait to shoot the next one.
        for (int i = webs.Count - 1; i >= 0; i--)
        {
            Web web = webs[i];
            if (web.silk.Done) continue;

            web.silk.Simulate(web.mesh, Time.deltaTime, Probe);
            if (web.silk.Done && !web.silk.Attached) // hit nothing
            {
                webs.RemoveAt(i);
                Remove(web);
            }
        }
        Trim();
    }

    private float Radius => Mathf.Lerp(tapRadius, chargedRadius, Charge);
    private Vector3 Hand => player.transform.TransformPoint(handOffset);
    private Ray AimRay => aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

    private void Preview()
    {
        previewHolds = SpiderSilk.FindHooks(Hand, AimRay, range, Radius, maxAnchorReach, anchorCount, Probe,
                                            previewPoints, previewNormals, previewAngles, out _);
    }

    private void OnGUI()
    {
        if (!charging || Charge <= 0f) return;

        Color previous = GUI.color;

        // A dot where each anchor will hook. Red: not enough to hold a web.
        GUI.color = previewHolds ? new Color(1f, 1f, 1f, 0.75f) : new Color(1f, 0.4f, 0.4f, 0.75f);
        foreach (Vector3 point in previewPoints)
        {
            Vector3 screen = aimCamera.WorldToScreenPoint(point);
            if (screen.z <= 0f) continue;
            GUI.DrawTexture(new Rect(screen.x - 2f, Screen.height - screen.y - 2f, 4f, 4f), Texture2D.whiteTexture);
        }

        // Charge bar under the crosshair
        var bar = new Rect(Screen.width * 0.5f - 40f, Screen.height * 0.5f + 24f, 80f, 6f);
        GUI.color = new Color(0f, 0f, 0f, 0.5f);
        GUI.DrawTexture(bar, Texture2D.whiteTexture);
        GUI.color = previewHolds ? Color.white : new Color(1f, 0.4f, 0.4f, 1f);
        bar.width *= Charge;
        GUI.DrawTexture(bar, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private void Shoot(float radius)
    {
        Web web = CreateWeb();
        web.silk.Launch(web.mesh, Hand, AimRay, range, radius, maxAnchorReach, anchorCount,
                        shotSpeed, threadWidth, silkColor, Probe, Charge <= 0f);
        web.renderer.enabled = true;
        cooldownTimer = cooldown;
    }

    private void Trim()
    {
        // Only webs that took hold count, so a miss never costs you an older one.
        int held = 0;
        for (int i = webs.Count - 1; i >= 0; i--)
        {
            if (!webs[i].silk.Attached || ++held <= Mathf.Max(1, maxWebs)) continue;
            Remove(webs[i]);
            webs.RemoveAt(i);
        }
    }

    private bool Probe(Vector3 origin, Vector3 direction, float distance, out RaycastHit hit)
    {
        return Nearest(new Ray(origin, direction), distance, out hit);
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
        return web;
    }

    private static void Remove(Web web)
    {
        if (web.mesh != null) Destroy(web.mesh);
        if (web.root != null) Destroy(web.root);
    }
}