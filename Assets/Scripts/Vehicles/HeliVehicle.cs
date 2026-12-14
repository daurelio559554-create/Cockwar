using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The attack helicopter power-up. Dropped by the supply plane like the tank (never more than one on
/// the map); it comes down slowly on its own rotor.
///
///  - Get in: walk up to it on your turn and press the Vehicle key (F). Press F again to climb out
///    (in the air too: you drop out and fall).
///  - Fly: A / D to move, hold Jump (Space) to climb; let go and it sinks gently. It faces the mouse.
///  - Fire: click the left mouse button. It lets off a quick burst of small rockets toward the mouse
///    (Heli Rocket Count of them, a little spread). Each rocket has a small blast. The burst ends the turn.
///  - The pilot is armoured, like in the tank. The helicopter has its own health; at 0 it explodes
///    and the pilot drops out (with some damage). The pilot stays in between turns, and the
///    helicopter hovers where it was left.
///
/// Made in code by CrateDropManager; all settings are in the Helicopter section of CrateSettings.
/// Art: Assets/Scenes/Resources/Vehicles/HeliBody and HeliRotor (empty = a plain grey stand-in).
/// </summary>
public class HeliVehicle : MonoBehaviour
{
    /// <summary>The helicopter on the map, or null.</summary>
    public static HeliVehicle Current { get; private set; }

    /// <summary>True if this cockroach is flying the helicopter.</summary>
    public static bool IsInside(CockroachMovement player) => player != null && Current != null && Current.pilot == player;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Current = null;

    private const int SortingOrder = 17;

    // Where the parts sit, measured on the HeliBody / HeliRotor PNGs (fractions of the body sprite's
    // world size, from its centre, facing right).
    private static readonly Vector2 RotorHub = new Vector2(0.076f, 0.479f);
    private const float RotorWidth = 0.923f;
    private static readonly Vector2 RocketPod = new Vector2(0.079f, -0.258f);
    private static readonly Vector2 BodyCenter = new Vector2(0.12f, -0.05f);
    private static readonly Vector2 BodySize = new Vector2(0.72f, 0.62f);

    private CrateSettings settings;
    private TurnManager turnManager;
    private float acidY;
    private float width;
    private float height;

    private Rigidbody2D body;
    private BoxCollider2D box;
    private Health health;
    private Transform visual;
    private SpriteRenderer hull;
    private Transform rotor;
    private float rotorBaseScale;
    private PixelNumber healthText;
    private PixelNumber prompt;
    private int shownHealth = -1;
    private bool facingLeft;
    private bool landing = true;   // coming down after the drop
    private bool destroyed;

    private CockroachMovement pilot;
    private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
    private readonly List<Collider2D> triggeredColliders = new List<Collider2D>();
    private RigidbodyType2D pilotBodyType;

    private Vector2 flyInput;

    // Cockroaches walk through the helicopter instead of standing on it, and a shot fired from
    // inside it flies out instead of hitting it point-blank. Shots from outside still hurt it.
    private float landingStill;
    private float playerCheckTimer;
    private readonly List<CockroachShooting> watchedShooters = new List<CockroachShooting>();

    /// <summary>The cockroach flying it, or null.</summary>
    public CockroachMovement Pilot => pilot;

    /// <summary>True once it has touched down after the drop.</summary>
    public bool HasLanded => !landing;

    /// <summary>The helicopter's own collider (its rockets ignore it).</summary>
    public Collider2D Box => box;

    public static HeliVehicle Create(CrateSettings settings, Vector2 position, float acidY)
    {
        GameObject go = new GameObject("Helicopter");
        go.SetActive(false);
        go.transform.position = position;

        HeliVehicle heli = go.AddComponent<HeliVehicle>();
        heli.settings = settings;
        heli.acidY = acidY;
        heli.Build();

        go.SetActive(true);
        Current = heli;
        return heli;
    }

    private void Build()
    {
        width = Mathf.Max(6f, settings.heliWidth);

        visual = new GameObject("Visual").transform;
        visual.SetParent(transform, false);

        Sprite bodySprite = Resources.Load<Sprite>("Vehicles/HeliBody");
        Sprite rotorSprite = Resources.Load<Sprite>("Vehicles/HeliRotor");
        if (bodySprite == null) Debug.LogWarning("HeliVehicle: Vehicles/HeliBody not found in a Resources folder. Using a plain stand-in.");

        GameObject hullObject = new GameObject("Body");
        hullObject.transform.SetParent(visual, false);
        hull = hullObject.AddComponent<SpriteRenderer>();
        hull.sprite = bodySprite != null ? bodySprite : WeaponArt.Pixel();
        hull.sortingOrder = SortingOrder;
        if (bodySprite == null) hull.color = new Color(0.45f, 0.5f, 0.4f);
        WeaponFx.SetWidth(hull, width);
        height = bodySprite != null
            ? hull.sprite.bounds.size.y * Mathf.Abs(hull.transform.localScale.y)
            : width * 0.3f;
        if (bodySprite == null) hull.transform.localScale = new Vector3(hull.transform.localScale.x, height / hull.sprite.bounds.size.y, 1f);

        if (rotorSprite != null)
        {
            SpriteRenderer blades = WeaponFx.MakeSprite("Rotor", rotorSprite, Vector2.zero, width * RotorWidth, SortingOrder + 1, visual);
            rotor = blades.transform;
            rotorBaseScale = rotor.localScale.x;
        }

        body = gameObject.AddComponent<Rigidbody2D>();
        body.mass = 6f;
        body.gravityScale = 0f;
        body.freezeRotation = true;
        body.interpolation = RigidbodyInterpolation2D.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        body.sleepMode = RigidbodySleepMode2D.NeverSleep;

        box = gameObject.AddComponent<BoxCollider2D>();
        box.size = new Vector2(width * BodySize.x, height * BodySize.y);

        health = gameObject.AddComponent<Health>();
        health.maxHealth = settings.heliHealth;
        health.OnDeath += HandleDestroyed;

        healthText = new PixelNumber(null, "Heli Health", 0, 120, 0.35f);
        healthText.SetColor(Color.white);
        prompt = new PixelNumber(null, "Heli Prompt", 0, 121, 0.35f);
        prompt.SetColor(new Color(1f, 0.9f, 0.3f, 1f));
        prompt.SetActive(false);

        ApplyFacing();
    }

    private void ApplyFacing()
    {
        float side = facingLeft ? -1f : 1f;
        hull.flipX = facingLeft;
        if (rotor != null)
        {
            rotor.GetComponent<SpriteRenderer>().flipX = facingLeft;
            rotor.localPosition = new Vector3(RotorHub.x * width * side, RotorHub.y * height, 0f);
        }
        box.offset = new Vector2(BodyCenter.x * width * side, BodyCenter.y * height);
    }

    // =====================================================================
    // Every frame
    // =====================================================================

    private void Update()
    {
        if (destroyed) return;

        // Keep the players out of the helicopter's way (checked now and then, in case anyone joins late).
        playerCheckTimer -= Time.deltaTime;
        if (playerCheckTimer <= 0f)
        {
            playerCheckTimer = 1f;
            IgnorePlayers();
        }

        if (transform.position.y < acidY)
        {
            Explode(false);
            return;
        }

        flyInput = Vector2.zero;

        if (pilot != null)
        {
            if (!MatchTeam.IsAlive(pilot))
            {
                CockroachMovement rider = pilot;
                Eject(0);
                TankVehicle.ReturnHome(rider);
            }
            else if (pilot.isMyTurn && !GameMenu.IsPaused) PilotControls();
            else prompt.SetActive(false);
        }
        else
        {
            UpdateEnterPrompt();
        }

        UpdateHealthText();
    }

    private void FixedUpdate()
    {
        if (destroyed) return;

        Vector2 v = body.linearVelocity;

        if (landing)
        {
            // Coming down after the drop: a slow, steady descent. If something holds it up (it stopped
            // falling for a moment), it has landed, even if no collision was reported.
            landingStill = v.y > -0.2f ? landingStill + Time.fixedDeltaTime : 0f;
            if (landingStill > 0.25f) Land();
            body.gravityScale = 0f;
            v.x = 0f;
            v.y = -settings.parachuteFallSpeed;
        }
        else if (pilot != null)
        {
            // Flown (or hovering between turns): no gravity, the controls set the speed.
            body.gravityScale = 0f;
            float lift = flyInput.y > 0f ? settings.heliClimbSpeed : -settings.heliSinkSpeed;
            if (!pilot.isMyTurn) lift = 0f;   // hovers where it was left
            Vector2 target = new Vector2(flyInput.x * settings.heliSpeed, lift);
            v = Vector2.MoveTowards(v, target, settings.heliAcceleration * Time.fixedDeltaTime);
        }
        else
        {
            // Nobody inside: it settles to the ground.
            body.gravityScale = 2f;
            v.x = Mathf.MoveTowards(v.x, 0f, 20f * Time.fixedDeltaTime);
            v.y = Mathf.Max(v.y, -settings.parachuteFallSpeed);
        }

        // Stay inside the map and under the ceiling.
        TerrainGenerator terrain = TerrainGenerator.Instance;
        if (terrain != null)
        {
            Rect map = terrain.WorldBounds;
            Vector2 p = body.position;
            float ceiling = Mathf.Max(terrain.HighestGroundY(), map.yMax) + settings.heliCeilingAboveMap;
            if (p.x < map.xMin + width * 0.5f && v.x < 0f) v.x = 0f;
            if (p.x > map.xMax - width * 0.5f && v.x > 0f) v.x = 0f;
            if (p.y > ceiling && v.y > 0f) v.y = 0f;
        }

        body.linearVelocity = v;

        if (pilot != null)
        {
            Rigidbody2D pilotBody = pilot.GetComponent<Rigidbody2D>();
            Vector2 seat = body.position + box.offset;
            if (pilotBody != null) pilotBody.position = seat;
            pilot.transform.position = seat;
        }
    }

    private void LateUpdate()
    {
        if (destroyed) return;

        // Rotor: the blades seen from the side "spin" by squashing in and out. Slower without a pilot.
        if (rotor != null)
        {
            float speed = pilot != null || landing ? 28f : 6f;
            float s = Mathf.Lerp(0.15f, 1f, Mathf.Abs(Mathf.Cos(Time.time * speed)));
            rotor.localScale = new Vector3(rotorBaseScale * s, rotor.localScale.y, 1f);
        }

        // Lean into the way it is flying, nose down when moving forward.
        float lean = -Mathf.Clamp(body.linearVelocity.x / Mathf.Max(1f, settings.heliSpeed), -1f, 1f) * 12f;
        visual.localRotation = Quaternion.Slerp(visual.localRotation, Quaternion.Euler(0f, 0f, lean), 8f * Time.deltaTime);

        Vector3 top = transform.position + Vector3.up * (height * 0.8f);
        healthText.Transform.position = top;
        prompt.Transform.position = top + Vector3.up * 2.6f;
    }

    private void OnCollisionEnter2D(Collision2D collision) => Land();

    private void Land()
    {
        if (!landing) return;
        landing = false;
        if (settings.landSound != null) Sfx.Play(settings.landSound, settings.crateVolume);
        for (int i = 0; i < 5; i++)
            FxPuff.Smoke((Vector2)transform.position + Vector2.down * height * 0.4f + Random.insideUnitCircle * width * 0.3f, width * 0.15f);
    }

    // =====================================================================
    // Flying and shooting
    // =====================================================================

    private void PilotControls()
    {
        // A rat gets out only next to their parked Rat Tank, straight back into it.
        KeyCode vehicleKey = GameSettings.Key(GameAction.Vehicle);
        TankVehicle home = TankVehicle.HomeOf(pilot);
        bool canLeave = home == null || TankVehicle.CloseToHome(pilot, EnterArea());
        prompt.SetActive(home != null && canLeave);
        if (home != null && canLeave) prompt.SetText("PRESS " + vehicleKey.ToString().ToUpperInvariant());

        if (Input.GetKeyDown(vehicleKey) && canLeave)
        {
            CockroachMovement rider = pilot;
            Eject(0);
            if (home != null) home.Board(rider);
            prompt.SetActive(false);
            return;
        }

        if (Input.GetKey(GameSettings.Key(GameAction.MoveLeft))) flyInput.x -= 1f;
        if (Input.GetKey(GameSettings.Key(GameAction.MoveRight))) flyInput.x += 1f;
        if (Input.GetKey(GameSettings.Key(GameAction.Jump))) flyInput.y = 1f;

        // Face the mouse.
        Vector2 mouse = WeaponFx.MouseWorld();
        bool left = mouse.x < transform.position.x;
        if (left != facingLeft)
        {
            facingLeft = left;
            ApplyFacing();
        }

        Vector2 pod = PodPosition();
        Vector2 aim = mouse - pod;
        if (aim.sqrMagnitude < 0.01f) aim = facingLeft ? Vector2.left : Vector2.right;
        PathPreview.ShowPath(pod, aim.normalized, 28f, 1.2f, new Color(1f, 0.55f, 0.15f), false);

        if (Input.GetMouseButtonDown(0)) Fire(aim.normalized);
    }

    /// <summary>World position of the rocket pod.</summary>
    public Vector2 PodPosition()
    {
        float side = facingLeft ? -1f : 1f;
        return visual.TransformPoint(new Vector3(RocketPod.x * width * side, RocketPod.y * height, 0f));
    }

    private void Fire(Vector2 direction)
    {
        HeliBurst.Launch(this, settings, direction);
        if (settings.heliFireSound != null) Sfx.Play(settings.heliFireSound, settings.crateVolume);

        // Reported like a special attack: the turn waits until every rocket has gone off.
        CockroachShooting shooting = pilot.GetComponent<CockroachShooting>();
        if (shooting != null) shooting.ReportVehicleShot(null);
    }

    // =====================================================================
    // Getting in and out
    // =====================================================================

    private void UpdateEnterPrompt()
    {
        CockroachMovement candidate = NearbyActivePlayer();
        prompt.SetActive(candidate != null);
        if (candidate == null) return;

        prompt.SetText("PRESS " + GameSettings.Key(GameAction.Vehicle).ToString().ToUpperInvariant());
        if (Input.GetKeyDown(GameSettings.Key(GameAction.Vehicle)) && !GameMenu.IsPaused)
        {
            // A rat swapping in leaves their Rat Tank parked.
            TankVehicle home = TankVehicle.HomeOf(candidate);
            if (home != null && home.Driver == candidate) home.Park();
            Enter(candidate);
        }
    }

    private CockroachMovement NearbyActivePlayer()
    {
        if (landing) return null;

        if (turnManager == null) turnManager = FindFirstObjectByType<TurnManager>();
        CockroachMovement player = turnManager != null ? turnManager.CurrentPlayer : null;
        if (player == null || !player.isMyTurn || !MatchTeam.IsAlive(player)) return null;
        // Already in a vehicle: only a rat in their own Rat Tank may swap.
        bool rat = TankVehicle.InHomeTank(player);
        if (TankVehicle.IsInside(player) && !rat) return null;

        CockroachShooting shooting = player.GetComponent<CockroachShooting>();
        if (shooting != null && shooting.FiringLocked) return null;

        Bounds area = EnterArea();
        if (rat) return TankVehicle.CloseToHome(player, area) ? player : null;

        Collider2D playerBody = player.GetComponent<Collider2D>();
        Vector2 point = playerBody != null ? (Vector2)playerBody.bounds.center : (Vector2)player.transform.position;
        return area.Contains(new Vector3(point.x, point.y, area.center.z)) ? player : null;
    }

    private Bounds EnterArea()
    {
        Bounds area = box.bounds;
        area.Expand(settings.tankEnterRange * 2f);
        return area;
    }

    private void Enter(CockroachMovement player)
    {
        pilot = player;
        prompt.SetActive(false);

        CockroachShooting shooting = player.GetComponent<CockroachShooting>();
        if (shooting != null)
        {
            shooting.CancelCharge();
            shooting.InVehicle = true;
        }

        player.ExternalControl = true;
        Rigidbody2D playerBody = player.GetComponent<Rigidbody2D>();
        if (playerBody != null)
        {
            pilotBodyType = playerBody.bodyType;
            playerBody.linearVelocity = Vector2.zero;
            playerBody.bodyType = RigidbodyType2D.Kinematic;
        }

        hiddenRenderers.Clear();
        foreach (Renderer part in player.GetComponentsInChildren<Renderer>())
        {
            if (!part.enabled) continue;
            part.enabled = false;
            hiddenRenderers.Add(part);
        }

        triggeredColliders.Clear();
        foreach (Collider2D col in player.GetComponentsInChildren<Collider2D>())
        {
            if (col.isTrigger) continue;
            col.isTrigger = true;
            triggeredColliders.Add(col);
        }

        if (settings.tankEnterSound != null) Sfx.Play(settings.tankEnterSound, settings.crateVolume);
    }

    private void Eject(int damage)
    {
        if (pilot == null) return;
        CockroachMovement player = pilot;
        pilot = null;

        foreach (Renderer part in hiddenRenderers) if (part != null) part.enabled = true;
        foreach (Collider2D col in triggeredColliders) if (col != null) col.isTrigger = false;
        hiddenRenderers.Clear();
        triggeredColliders.Clear();

        Vector2 outside = (Vector2)transform.position + Vector2.down * (height * 0.6f);
        // Landed: step out on top instead of into the ground.
        if (TerrainGenerator.Instance != null && TerrainGenerator.Instance.IsSolidAt(outside))
            outside = (Vector2)transform.position + Vector2.up * (height * 0.8f);

        Rigidbody2D playerBody = player.GetComponent<Rigidbody2D>();
        if (playerBody != null)
        {
            playerBody.bodyType = pilotBodyType;
            playerBody.position = outside;
            playerBody.linearVelocity = Vector2.zero;
        }
        player.transform.position = outside;
        player.ExternalControl = false;
        player.BeginFreeFall();

        CockroachShooting shooting = player.GetComponent<CockroachShooting>();
        if (shooting != null) shooting.InVehicle = false;

        if (damage > 0) WeaponFx.Damage(player, damage);
    }

    // =====================================================================
    // Health and destruction
    // =====================================================================

    private void UpdateHealthText()
    {
        int value = Mathf.Max(0, health.CurrentHealth);
        if (value == shownHealth) return;
        shownHealth = value;
        healthText.SetText(value.ToString());
    }

    private void HandleDestroyed() => Explode(true);

    private void Explode(bool withBlast)
    {
        if (destroyed) return;
        destroyed = true;

        Vector2 point = transform.position;
        CockroachMovement rider = pilot;
        Eject(withBlast ? settings.heliEjectDamage : 0);
        TankVehicle.ReturnHome(rider);   // a rat goes back to their parked Rat Tank

        if (withBlast)
        {
            Explosion.Spawn(settings.tankExplosionPrefab, point, explosion =>
            {
                explosion.maxDamage = settings.heliExplosionDamage;
                explosion.blastRadius = settings.heliExplosionRadius;
                explosion.craterRadius = settings.heliExplosionRadius * 0.8f;
                explosion.maxKnockback = 50f;
            });
            WeaponFx.FireBurst(point, width * 0.5f, 8);
            if (settings.tankDestroyedSound != null) Sfx.Play(settings.tankDestroyedSound, settings.crateVolume);
        }

        Destroy(gameObject);
    }

    // =====================================================================
    // Players pass through
    // =====================================================================

    private void IgnorePlayers()
    {
        foreach (CockroachMovement player in WeaponFx.AllPlayers())
        {
            if (player == null) continue;
            foreach (Collider2D col in player.GetComponentsInChildren<Collider2D>(true))
                if (col != null) Physics2D.IgnoreCollision(col, box, true);

            CockroachShooting shooting = player.GetComponent<CockroachShooting>();
            if (shooting != null && !watchedShooters.Contains(shooting))
            {
                shooting.OnProjectileLaunched += HandleShot;
                watchedShooters.Add(shooting);
            }
        }
    }

    /// <summary>A shot that starts inside the helicopter (a cockroach standing in it) flies out through it.</summary>
    private void HandleShot(Projectile shot)
    {
        if (shot == null || box == null || destroyed) return;
        Bounds area = box.bounds;
        area.Expand(1f);
        Vector3 p = shot.transform.position;
        if (!area.Contains(new Vector3(p.x, p.y, area.center.z))) return;
        foreach (Collider2D col in shot.GetComponentsInChildren<Collider2D>())
            Physics2D.IgnoreCollision(col, box, true);
    }

    private void OnDestroy()
    {
        foreach (CockroachShooting shooting in watchedShooters)
            if (shooting != null) shooting.OnProjectileLaunched -= HandleShot;
        watchedShooters.Clear();
        if (Current == this) Current = null;
        if (health != null) health.OnDeath -= HandleDestroyed;
        healthText?.Destroy();
        prompt?.Destroy();
        Eject(0);
    }
}

/// <summary>
/// One helicopter burst: lets off the rockets one after another from the pod. While it (or any of
/// its rockets) exists, the turn stays open, the same way special attacks hold it.
/// </summary>
public class HeliBurst : AttackRunner
{
    private HeliVehicle heli;
    private CrateSettings settings;
    private Vector2 direction;
    private Vector2 lastPod;
    private int left;
    private float timer;

    public static void Launch(HeliVehicle heli, CrateSettings settings, Vector2 direction)
    {
        HeliBurst burst = new GameObject("Heli Burst").AddComponent<HeliBurst>();
        burst.heli = heli;
        burst.settings = settings;
        burst.direction = direction;
        burst.left = Mathf.Max(1, settings.heliRocketCount);
        burst.lastPod = heli.PodPosition();
    }

    private void Update()
    {
        timer -= Time.deltaTime;
        while (timer <= 0f && left > 0)
        {
            timer += Mathf.Max(0.01f, settings.heliRocketInterval);
            FireOne(left == Mathf.Max(1, settings.heliRocketCount));
            left--;
        }

        if (left <= 0) Destroy(gameObject);
    }

    private void FireOne(bool first)
    {
        if (heli != null) lastPod = heli.PodPosition();

        float spread = Random.Range(-settings.heliRocketSpread, settings.heliRocketSpread);
        Vector2 dir = Quaternion.Euler(0f, 0f, spread) * direction;
        HeliRocket rocket = HeliRocket.Launch(settings, lastPod, dir * settings.heliRocketSpeed, heli != null ? heli.Box : null);

        FxPuff.Smoke(lastPod, 2f, 0.5f);
        if (first) WeaponFx.Follow(rocket.transform);
    }
}

/// <summary>A small helicopter rocket: flies almost straight, smoke trail, small blast on the first solid thing it touches.</summary>
public class HeliRocket : AttackRunner
{
    private CrateSettings settings;
    private Vector2 velocity;
    private Collider2D ignore;
    private float trailTimer;
    private float bottomY;
    private float life = 6f;

    public static HeliRocket Launch(CrateSettings settings, Vector2 position, Vector2 velocity, Collider2D ignore)
    {
        SpriteRenderer art = WeaponFx.MakeSprite("Heli Rocket", WeaponArt.Rocket(), position, settings.heliRocketSize, 44);
        HeliRocket rocket = art.gameObject.AddComponent<HeliRocket>();
        rocket.settings = settings;
        rocket.velocity = velocity;
        rocket.ignore = ignore;
        art.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(velocity.y, velocity.x) * Mathf.Rad2Deg);

        TerrainGenerator terrain = TerrainGenerator.Instance;
        rocket.bottomY = terrain != null ? terrain.WorldBounds.yMin - 40f : position.y - 400f;
        return rocket;
    }

    private void Update()
    {
        velocity += Vector2.down * settings.heliRocketGravity * Time.deltaTime;

        Vector2 from = transform.position;
        Vector2 to = from + velocity * Time.deltaTime;

        if (Hit(from, to, out Vector2 point))
        {
            Impact(point);
            Destroy(gameObject);
            return;
        }

        life -= Time.deltaTime;
        if (to.y < bottomY || life <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        transform.position = to;
        transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(velocity.y, velocity.x) * Mathf.Rad2Deg);

        trailTimer -= Time.deltaTime;
        if (trailTimer <= 0f)
        {
            trailTimer = 0.05f;
            FxPuff.Smoke(to - velocity.normalized * settings.heliRocketSize * 0.6f, settings.heliRocketSize * 0.7f, 0.6f);
        }
    }

    /// <summary>First solid (non-trigger) collider on the way, skipping the helicopter itself.</summary>
    private bool Hit(Vector2 from, Vector2 to, out Vector2 point)
    {
        foreach (RaycastHit2D hit in Physics2D.LinecastAll(from, to))
        {
            if (hit.collider == null || hit.collider.isTrigger || hit.collider == ignore) continue;
            point = hit.point;
            return true;
        }

        point = to;
        return false;
    }

    private void Impact(Vector2 point)
    {
        WeaponEffectArt art = WeaponEffectArt.Get();
        GameObject prefab = settings.heliRocketExplosionPrefab != null ? settings.heliRocketExplosionPrefab : settings.tankExplosionPrefab;
        float radius = settings.heliRocketBlastRadius;
        WeaponFx.Blast(prefab, point, explosion =>
        {
            explosion.maxDamage = settings.heliRocketDamage;
            explosion.minDamageFraction = 0.4f;
            explosion.blastRadius = radius;
            explosion.craterRadius = radius * 0.85f;
            explosion.maxKnockback = settings.heliRocketKnockback;
        }, art != null ? art.rocketBlast : null, radius * 4f, 16f, 0.08f);
        WeaponFx.Shake(0.8f, 0.12f);
    }
}
