using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Edo's Webbed Shooter. Tap right click (left trigger) for a regular web, or hold up to 3 seconds for a wider one.
/// Anchors stick to what is around the crosshair and the silk settles between them (see SpiderSilk).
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
    [SerializeField] private float shotSpeed = 70f;
    [SerializeField] private float cooldown = 0.4f;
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
    private Web flying;
    private float cooldownTimer;
    private bool charging;
    private float chargeTime;

    private PlayerController player;
    private PlayerInputHandler input;
    private Camera aimCamera;
    private Material material;

    protected override string DefaultName => "Webbed Shooter";
    public override bool IsBusy => charging || flying != null;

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

        // Switching character: the web in flight is dropped.
        if (flying != null && flying.root != null) { webs.Remove(flying); Remove(flying); }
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

        if (Time.timeScale <= 0f) charging = false; // a menu opened: don't fire

        if (!charging && flying == null && cooldownTimer <= 0f && input.Aim.WasPressedThisFrame())
        {
            charging = true;
            chargeTime = 0f;
        }
        else if (charging)
        {
            chargeTime = Mathf.Min(chargeTime + Time.deltaTime, maxChargeTime);
            if (!input.Aim.IsPressed())
            {
                charging = false;
                Shoot(Mathf.Lerp(tapRadius, chargedRadius, Charge));
            }
        }

        if (flying != null)
            {
            flying.silk.Simulate(flying.mesh, Time.deltaTime, Probe);
            if (flying.silk.Done)
            {
                if (!flying.silk.Attached) { webs.Remove(flying); Remove(flying); }
                flying = null;
            }
        }
    }

    private void OnGUI()
    {
        if (!charging || Charge <= 0f) return;

        // Charge bar under the crosshair
        var bar = new Rect(Screen.width * 0.5f - 40f, Screen.height * 0.5f + 24f, 80f, 6f);
        Color previous = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.5f);
        GUI.DrawTexture(bar, Texture2D.whiteTexture);
        GUI.color = Color.white;
        bar.width *= Charge;
        GUI.DrawTexture(bar, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    private void Shoot(float radius)
    {
        Ray aim = aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        Vector3 hand = player.transform.TransformPoint(handOffset);

        flying = CreateWeb();
        flying.silk.Launch(flying.mesh, hand, aim, range, radius, maxAnchorReach, anchorCount,
                           shotSpeed, threadWidth, silkColor, Probe);
        flying.renderer.enabled = true;
        cooldownTimer = cooldown;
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