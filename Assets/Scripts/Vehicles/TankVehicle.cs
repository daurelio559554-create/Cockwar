using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// How a tank looks and where its parts sit. Every position is a fraction of the hull sprite's
/// world size, measured from the hull's centre with the tank facing right, so the same numbers work
/// at any width. TankVehicle mirrors them when the tank faces left.
/// </summary>
public class TankLook
{
    public Sprite hull;
    public Sprite barrel;

    /// <summary>Optional writing on the hull that must never be mirrored (the RAT TANK letters).</summary>
    public Sprite decal;

    /// <summary>World width of the hull sprite.</summary>
    public float width = 26f;

    /// <summary>
    /// Optional turret art (same canvas as the hull). The whole turret turns to follow the mouse,
    /// up to Tank Turret Max Pitch, and the cannon on it does the rest.
    /// </summary>
    public Sprite turret;

    /// <summary>Where the turret turns, from the hull centre (x in hull widths, y in hull heights).</summary>
    public Vector2 turretPivot = new Vector2(0f, 0.32f);

    /// <summary>Where the cannon turns, from the turret pivot (x in hull widths, y in hull heights).</summary>
    public Vector2 barrelPivot = Vector2.zero;

    /// <summary>Pivot to muzzle, in hull widths.</summary>
    public float barrelLength = 0.5f;

    /// <summary>World width of the barrel sprite, in hull widths.</summary>
    public float barrelSpriteWidth = 0.48f;

    /// <summary>The solid part of the tank (the collider), centre and size in hull sizes.</summary>
    public Vector2 bodyCenter = new Vector2(0f, -0.1f);
    public Vector2 bodySize = new Vector2(0.92f, 0.75f);

    /// <summary>The decal's centre, from the turret pivot (it sits on the turret).</summary>
    public Vector2 decalCenter;
    public float decalWidth;

    /// <summary>Show the small team-coloured flag while someone drives.</summary>
    public bool teamFlag = true;

    /// <summary>The plane-dropped tank: CrateSettings art, or the built-in pixel tank.</summary>
    public static TankLook Default(CrateSettings settings) => new TankLook
    {
        hull = settings.tankHullSprite != null ? settings.tankHullSprite : WeaponArt.TankHull(),
        barrel = settings.tankBarrelSprite != null ? settings.tankBarrelSprite : WeaponArt.TankBarrel(),
        width = Mathf.Max(4f, settings.tankWidth),
    };

    /// <summary>
    /// The Rat Tank fighter (Assets/Scenes/Resources/Vehicles). The numbers below were measured on
    /// those PNGs: if you redraw them, keep the same canvas layout or adjust these.
    /// </summary>
    public static TankLook RatTank(CrateSettings settings)
    {
        Sprite hull = Resources.Load<Sprite>("Vehicles/RatTankChassis");
        Sprite turret = Resources.Load<Sprite>("Vehicles/RatTankTurret");
        if (hull == null || turret == null)
        {
            Debug.LogWarning("TankLook: Vehicles/RatTankChassis or RatTankTurret not found in a Resources folder. The Rat Tank uses the plain tank art.");
            TankLook fallback = Default(settings);
            fallback.width = Mathf.Max(4f, settings.ratTankWidth);
            fallback.teamFlag = false;
            return fallback;
        }

        Sprite barrel = Resources.Load<Sprite>("Vehicles/RatTankBarrel");
        return new TankLook
        {
            hull = hull,
            turret = turret,
            barrel = barrel != null ? barrel : WeaponArt.TankBarrel(),
            decal = Resources.Load<Sprite>("Vehicles/RatTankDecal"),
            width = Mathf.Max(4f, settings.ratTankWidth),
            turretPivot = new Vector2(0.045f, -0.04f),
            barrelPivot = new Vector2(0.273f, 0.137f),
            barrelLength = 0.352f,
            barrelSpriteWidth = 0.38f,
            bodyCenter = new Vector2(0.065f, -0.081f),
            bodySize = new Vector2(0.86f, 0.80f),
            decalCenter = new Vector2(-0.082f, 0.12f),
            decalWidth = 0.141f,
            teamFlag = false,
        };
    }
}

/// <summary>
/// The tank. Two ways to get one:
///
///  - Dropped by the supply plane (CrateDropManager), never more than one on the map.
///    Get in: walk up to it on your turn and press the Tank key (F). A "PRESS F" prompt shows.
///    Press F again to climb out. The driver stays inside between turns (other players can't get in).
///  - The Rat Tank fighter (CHOOSE FIGHTERS screen): every member of that team starts inside their
///    own tank and can never leave it. The rat IS the tank: hits on the tank come off the player's
///    own health, and when that runs out the tank blows up.
///
/// Drive with A / D (it climbs hills up to Tank Max Climb Angle), jump with Space, aim the cannon with the mouse, hold and release the left mouse button to fire
/// a heavy shell (that ends the turn, like any shot).
///
/// The hull leans to follow the slope it is standing on (up to Tank Max Tilt). Only the art leans:
/// the physics body stays upright so the tank never rolls over. The cannon keeps aiming at the
/// mouse in world terms, and can't dip more than Tank Max Depression below the hull's own line.
///
/// The driver is armoured: explosions, lasers and fire hurt the tank, not them. At 0 health a
/// dropped tank explodes and throws the driver out (with some damage). Sinking in the acid loses it.
///
/// Made in code by CrateDropManager / MatchSetup; all settings are in the Tank section of CrateSettings.
/// </summary>
public class TankVehicle : MonoBehaviour
{
    /// <summary>The plane-dropped tank on the map, or null. (Rat Tanks don't count.)</summary>
    public static TankVehicle Current { get; private set; }

    private static readonly List<TankVehicle> all = new List<TankVehicle>();

    /// <summary>Every tank on the map, the Rat Tanks included.</summary>
    public static IReadOnlyList<TankVehicle> All => all;

    private const int SortingOrder = 16;

    private CrateSettings settings;
    private TankLook look;
    private TurnManager turnManager;
    private float acidY;
    private float width;
    private float height;

    private Rigidbody2D body;
    private BoxCollider2D box;
    private Health health;
    private Transform visual;
    private SpriteRenderer hull;
    private SpriteRenderer decal;
    private Transform turret;
    private SpriteRenderer turretArt;
    private SpriteRenderer barrelArt;
    private bool turretLeft;
    private float groundOffset;
    private Transform barrelPivot;
    private SpriteRenderer flag;
    private GameObject parachute;
    private PixelNumber healthText;
    private PixelNumber prompt;
    private int shownHealth = -1;
    private bool facingLeft;

    private CockroachMovement driver;
    private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
    private readonly List<Collider2D> triggeredColliders = new List<Collider2D>();
    private RigidbodyType2D driverBodyType;
    private float driverHeight = 2f;

    private float driveInput;
    private float aimAngle = 30f;
    private bool charging;
    private float chargeStart;
    private bool destroyed;

    private float tilt;

    // Climbing and jumping.
    private bool jumpQueued;
    private float nextJumpTime;
    private bool grounded;
    private readonly ContactPoint2D[] contacts = new ContactPoint2D[16];
    private static PhysicsMaterial2D slickMaterial;   // while driving or in the air: slides over bumps
    private static PhysicsMaterial2D gripMaterial;    // standing still: doesn't slide down hills

    /// <summary>True once the tank has touched down.</summary>
    public bool HasLanded { get; private set; }

    /// <summary>The cockroach inside, or null.</summary>
    public CockroachMovement Driver => driver;

    /// <summary>True for a Rat Tank: its owner's health is the tank's health.</summary>
    public bool IsCharacter { get; private set; }

    // Rat Tank: the player it belongs to. They can hop out into a power-up (the dropped tank or the
    // helicopter), leaving this one parked; hits on it still come off their health.
    private CockroachMovement owner;

    /// <summary>The solid part of the tank, in world space.</summary>
    public Bounds BodyBounds => box.bounds;

    /// <summary>The Rat Tank that belongs to this player (parked or not), or null.</summary>
    public static TankVehicle HomeOf(CockroachMovement player)
    {
        if (player == null) return null;
        foreach (TankVehicle tank in all)
            if (tank != null && tank.IsCharacter && tank.owner == player && !tank.destroyed) return tank;
        return null;
    }

    /// <summary>True while this player is sitting in their own Rat Tank (so they may swap into a power-up).</summary>
    public static bool InHomeTank(CockroachMovement player)
    {
        TankVehicle home = HomeOf(player);
        return home != null && home.driver == player;
    }

    /// <summary>Rat Tank: the rat climbs out to swap into a power-up. The tank stays parked.</summary>
    public void Park()
    {
        if (IsCharacter && driver != null) Eject(0);
    }

    /// <summary>Rat Tank: its rat climbs back in.</summary>
    public void Board(CockroachMovement player)
    {
        if (destroyed || driver != null || player == null) return;
        Enter(player);
        FxPuff.Smoke(transform.position, width * 0.25f);
    }

    /// <summary>
    /// Puts a rat that has just left a power-up back into their parked Rat Tank, wherever it is
    /// (used when the power-up blows up, sinks or its rat dies). Does nothing for other players.
    /// </summary>
    public static void ReturnHome(CockroachMovement player)
    {
        TankVehicle home = HomeOf(player);
        if (home != null && home.driver == null) home.Board(player);
    }

    /// <summary>True if a vehicle's area (already widened by the enter range) touches this rat's parked tank.</summary>
    public static bool CloseToHome(CockroachMovement player, Bounds area)
    {
        TankVehicle home = HomeOf(player);
        return home != null && area.Intersects(home.box.bounds);
    }

    /// <summary>True if this cockroach is sitting in any vehicle (explosions and damage skip it).</summary>
    public static bool IsInside(CockroachMovement player)
    {
        if (player == null) return false;
        foreach (TankVehicle tank in all)
            if (tank != null && tank.driver == player) return true;
        return HeliVehicle.IsInside(player);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        all.Clear();
        Current = null;
    }

    /// <summary>The plane-dropped tank.</summary>
    public static TankVehicle Create(CrateDropManager manager, CrateSettings settings, Vector2 position, bool withParachute, float acidY)
    {
        TankVehicle tank = Build(settings, TankLook.Default(settings), position, withParachute, acidY, false);
        Current = tank;
        return tank;
    }

    /// <summary>
    /// A Rat Tank: built standing on the ground where the player is, with the player already inside
    /// for good. Its health is the player's health.
    /// </summary>
    public static TankVehicle CreateCharacter(CrateSettings settings, CockroachMovement player, float acidY)
    {
        TankLook look = TankLook.RatTank(settings);
        float aspect = look.hull != null ? look.hull.bounds.size.y / Mathf.Max(0.0001f, look.hull.bounds.size.x) : 0.5f;
        float h = look.width * aspect;

        // Put the bottom of the tank's body just above the player's feet.
        Vector2 feet = player.transform.position;
        Vector2 position = feet + Vector2.up * (-look.bodyCenter.y * h + look.bodySize.y * h * 0.5f + 0.5f);

        TankVehicle tank = Build(settings, look, position, false, acidY, true);
        tank.owner = player;
        tank.Enter(player);
        return tank;
    }

    private static TankVehicle Build(CrateSettings settings, TankLook look, Vector2 position, bool withParachute, float acidY, bool character)
    {
        // Built inactive, so Health starts with the tank's health instead of its default 100.
        GameObject go = new GameObject(character ? "Rat Tank" : "Tank");
        go.SetActive(false);
        go.transform.position = position;

        TankVehicle tank = go.AddComponent<TankVehicle>();
        tank.settings = settings;
        tank.look = look;
        tank.acidY = acidY;
        tank.IsCharacter = character;
        tank.BuildParts(withParachute);

        go.SetActive(true);
        all.Add(tank);
        return tank;
    }

    private void BuildParts(bool withParachute)
    {
        width = look.width;

        // Everything you see hangs under one "Visual" object, which leans with the slope.
        visual = new GameObject("Visual").transform;
        visual.SetParent(transform, false);

        // Hull.
        GameObject hullObject = new GameObject("Hull");
        hullObject.transform.SetParent(visual, false);
        hull = hullObject.AddComponent<SpriteRenderer>();
        hull.sprite = look.hull;
        hull.sortingOrder = SortingOrder;
        WeaponFx.SetWidth(hull, width);
        // From the sprite, not the renderer: the tank is still switched off here, so renderer bounds are empty.
        height = hull.sprite.bounds.size.y * Mathf.Abs(hull.transform.localScale.y);

        // Writing on the hull that must stay readable both ways.
        // Turret: turns as a whole toward the mouse. Without turret art it is just the cannon's mount.
        turret = new GameObject("Turret").transform;
        turret.SetParent(visual, false);
        if (look.turret != null)
        {
            GameObject turretObject = new GameObject("Turret Art");
            turretObject.transform.SetParent(turret, false);
            turretArt = turretObject.AddComponent<SpriteRenderer>();
            turretArt.sprite = look.turret;
            turretArt.sortingOrder = SortingOrder + 2;
            // Same canvas as the hull, so the same scale.
            turretObject.transform.localScale = hull.transform.localScale;
        }

        if (look.decal != null)
            decal = WeaponFx.MakeSprite("Decal", look.decal, Vector2.zero, width * look.decalWidth, SortingOrder + 3, turret);

        // Barrel, on the turret. Under the turret art; behind the hull when there is no turret art.
        barrelPivot = new GameObject("Barrel Pivot").transform;
        barrelPivot.SetParent(turret, false);
        barrelArt = WeaponFx.MakeSprite("Barrel", look.barrel, barrelPivot.position, width * look.barrelSpriteWidth,
                                        look.turret != null ? SortingOrder + 1 : SortingOrder - 1, barrelPivot);
        barrelArt.transform.localPosition = Vector3.zero;

        // Flag in the driver's team colour, only while someone is inside.
        flag = WeaponFx.MakeSprite("Flag", WeaponArt.Flag(), Vector2.zero, width * 0.16f, SortingOrder + 1, visual);
        flag.enabled = false;

        // Physics: heavy, upright.
        body = gameObject.AddComponent<Rigidbody2D>();
        body.mass = 12f;
        body.gravityScale = 4f;
        body.freezeRotation = true;
        body.interpolation = RigidbodyInterpolation2D.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        body.sleepMode = RigidbodySleepMode2D.NeverSleep;

        // Rounded corners, so the tank rides over pixel steps and slope edges instead of snagging on them.
        // The rounding sits outside the box, so the box is shrunk by it to keep the same outer size.
        box = gameObject.AddComponent<BoxCollider2D>();
        Vector2 outer = new Vector2(width * look.bodySize.x, height * look.bodySize.y);
        float corner = Mathf.Min(outer.x, outer.y) * 0.18f;
        box.edgeRadius = corner;
        box.size = outer - Vector2.one * corner * 2f;
        box.sharedMaterial = TreadMaterial(false);

        health = gameObject.AddComponent<Health>();
        if (IsCharacter)
        {
            // The rat's health lives on the player: the tank only passes its hits on (HandleCharacterHit).
            health.maxHealth = 100000;
            health.OnDamaged += HandleCharacterHit;
        }
        else
        {
            health.maxHealth = settings.tankHealth;
            health.OnDeath += HandleDestroyed;
        }

        healthText = new PixelNumber(null, "Tank Health", 0, 120, 0.35f);
        healthText.SetColor(Color.white);
        healthText.SetActive(!IsCharacter);   // a Rat Tank shows the player's own health bar instead
        prompt = new PixelNumber(null, "Tank Prompt", 0, 121, 0.35f);
        prompt.SetColor(new Color(1f, 0.9f, 0.3f, 1f));
        prompt.SetActive(false);

        ApplyFacing();

        if (withParachute)
        {
            parachute = new GameObject("Parachute");
            parachute.transform.SetParent(transform, false);
            parachute.transform.localPosition = new Vector3(0f, height * 0.45f, 0f);
            SpriteRenderer chute = parachute.AddComponent<SpriteRenderer>();
            chute.sprite = settings.parachuteSprite != null ? settings.parachuteSprite : CrateArt.Parachute();
            chute.sortingOrder = SortingOrder - 2;
            WeaponFx.SetWidth(chute, width * 1.2f);
        }
        else
        {
            HasLanded = true;
        }
    }

    /// <summary>Places the parts for the way the tank faces (the art is drawn facing right).</summary>
    private void ApplyFacing()
    {
        float side = facingLeft ? -1f : 1f;
        hull.flipX = facingLeft;

        turret.localPosition = new Vector3(look.turretPivot.x * width * side, look.turretPivot.y * height, 0f);
        flag.transform.localPosition = new Vector3(-width * 0.3f * side, height * 0.2f, 0f);
        box.offset = new Vector2(look.bodyCenter.x * width * side, look.bodyCenter.y * height);
        ApplyTurretFacing();
    }

    /// <summary>The turret faces the mouse's side on its own (it can look back over the tail).</summary>
    private void ApplyTurretFacing()
    {
        float side = turretLeft ? -1f : 1f;
        if (turretArt != null) turretArt.flipX = turretLeft;
        barrelArt.flipX = turretLeft;
        barrelPivot.localPosition = new Vector3(look.barrelPivot.x * width * side, look.barrelPivot.y * height, 0f);
        if (decal != null) decal.transform.localPosition = new Vector3(look.decalCenter.x * width * side, look.decalCenter.y * height, 0f);
    }

    /// <summary>
    /// Turns the turret toward the aim (as far as Turret Max Pitch allows) and the cannon the rest of
    /// the way, so the shot always leaves at exactly aimAngle.
    /// </summary>
    private void UpdateTurret()
    {
        float rel = Mathf.DeltaAngle(tilt, aimAngle);   // from the hull's line, 0 = ahead right, 180 = ahead left
        bool left = rel > 90f || rel < -90f;
        if (left != turretLeft)
        {
            turretLeft = left;
            ApplyTurretFacing();
        }

        float dip = Mathf.Max(0f, settings.tankMaxDepression);
        float maxPitch = look.turret != null ? Mathf.Max(0f, settings.tankTurretMaxPitch) : 0f;

        // Elevation above the hull's line on the side the turret faces.
        float elevation = turretLeft ? (rel > 0f ? 180f - rel : -180f - rel) : rel;
        float pitch = Mathf.Clamp(elevation, -dip, maxPitch);
        float sign = turretLeft ? -1f : 1f;

        turret.localRotation = Quaternion.Euler(0f, 0f, pitch * sign);
        barrelPivot.localRotation = Quaternion.Euler(0f, 0f, (elevation - pitch) * sign);
    }

    // =====================================================================
    // Every frame
    // =====================================================================

    private void Update()
    {
        if (destroyed) return;

        // Sank into the acid: lost (the driver is thrown out into it; a rat goes down with it).
        if (transform.position.y < acidY)
        {
            if (IsCharacter && owner != null) WeaponFx.Damage(owner, 100000, true);
            Explode(false);
            return;
        }

        // A Rat Tank goes up with its rat, even while parked.
        if (IsCharacter && owner != null && !MatchTeam.IsAlive(owner) && (driver == null || driver == owner))
        {
            Explode(true);
            return;
        }

        if (driver != null)
        {
            if (!MatchTeam.IsAlive(driver))
            {
                CockroachMovement rider = driver;
                Eject(0);
                ReturnHome(rider);   // a rat's tank then blows up with it
            }
            else if (driver.isMyTurn && !GameMenu.IsPaused)
            {
                DriverControls();
            }
            else
            {
                driveInput = 0f;
                charging = false;
                if (!IsCharacter) prompt.SetActive(false);
            }
        }
        else
        {
            driveInput = 0f;
            if (IsCharacter) prompt.SetActive(false);   // parked: nobody else can drive it
            else UpdateEnterPrompt();
        }

        UpdateHealthText();
    }

    private void FixedUpdate()
    {
        if (destroyed) return;

        // Parachute: float down slowly.
        if (parachute != null)
        {
            Vector2 v = body.linearVelocity;
            v.y = Mathf.Max(v.y, -settings.parachuteFallSpeed);
            v.x = 0f;
            body.linearVelocity = v;
        }
        else
        {
            // Driving (or rolling to a stop).
            float dt = Time.fixedDeltaTime;
            float speed = IsCharacter ? settings.ratTankSpeed : settings.tankSpeed;
            grounded = CheckGrounded();
            Vector2 v = body.linearVelocity;
            v.x = driveInput != 0f ? driveInput * speed : Mathf.MoveTowards(v.x, 0f, (grounded ? 60f : 30f) * dt);

            // Hill assist: driving into a slope or step that isn't too steep lifts the tank up it.
            if (driveInput != 0f && grounded && ClimbAhead(Mathf.Sign(driveInput), out float rise))
                v.y = Mathf.Max(v.y, Mathf.Min(rise / 0.08f, settings.tankClimbSpeed));

            // Jump.
            if (jumpQueued)
            {
                jumpQueued = false;
                if (grounded && settings.tankJumpSpeed > 0f && Time.time >= nextJumpTime)
                {
                    v.y = settings.tankJumpSpeed;
                    nextJumpTime = Time.time + Mathf.Max(0.1f, settings.tankJumpCooldown);
                    grounded = false;
                    FxPuff.Smoke((Vector2)transform.position + box.offset + Vector2.down * BoxHalf.y, width * 0.2f);
                }
            }

            // Grip only while standing still on the ground, so a parked tank stays put on a hill.
            PhysicsMaterial2D wanted = TreadMaterial(driveInput == 0f && grounded);
            if (box.sharedMaterial != wanted) box.sharedMaterial = wanted;

            body.linearVelocity = v;
        }

        // The driver rides inside. A Rat Tank's player sits at the top of the body, so their name
        // and health bar float just above the tank.
        if (driver != null)
        {
            Rigidbody2D driverBody = driver.GetComponent<Rigidbody2D>();
            Vector2 seat = IsCharacter
                ? body.position + box.offset + Vector2.up * (BoxHalf.y - driverHeight + 0.3f)
                : body.position + Vector2.up * height * 0.1f;
            if (driverBody != null) driverBody.position = seat;
            driver.transform.position = seat;
        }
    }

    private void LateUpdate()
    {
        if (destroyed) return;

        UpdateTilt();
        UpdateTurret();
        if (parachute != null)
            parachute.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(Time.time * 1.6f) * -5f);

        Vector3 top = transform.position + Vector3.up * (height * 0.75f);
        healthText.Transform.position = top;
        prompt.Transform.position = top + Vector3.up * 2.6f;
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (HasLanded || parachute == null) return;

        HasLanded = true;
        Destroy(parachute);
        parachute = null;
        if (settings.landSound != null) Sfx.Play(settings.landSound, settings.crateVolume);
        WeaponFx.Shake(2f, 0.3f);
        for (int i = 0; i < 6; i++) FxPuff.Smoke((Vector2)transform.position + Vector2.down * height * 0.4f + Random.insideUnitCircle * width * 0.4f, width * 0.2f);
    }

    // =====================================================================
    // Leaning with the slope
    // =====================================================================

    /// <summary>
    /// Feels for the ground under the front and back treads and leans the art to match, smoothly.
    /// In the air (or on the parachute) it slowly levels out again.
    /// </summary>
    private void UpdateTilt()
    {
        float maxTilt = Mathf.Max(0f, settings.tankMaxTilt);
        float target = 0f;
        float targetOffset = 0f;
        if (maxTilt > 0f && parachute == null && TryGroundAngle(out float angle, out float groundGap))
        {
            target = Mathf.Clamp(angle, -maxTilt, maxTilt);
            // The upright body rests on one corner on a slope, so the middle of the treads floats above
            // the ground. Lower the art onto the ground (only by a bit, never through it).
            targetOffset = Mathf.Clamp(groundGap, -height * 0.35f, height * 0.1f);
        }

        float dt = Time.deltaTime;
        tilt = Mathf.MoveTowardsAngle(tilt, target, Mathf.Max(1f, settings.tankTiltSpeed) * dt);
        groundOffset = Mathf.MoveTowards(groundOffset, targetOffset, height * 2f * dt);
        visual.localRotation = Quaternion.Euler(0f, 0f, tilt);
        visual.localPosition = new Vector3(0f, groundOffset, 0f);
    }

    private bool TryGroundAngle(out float angle, out float groundGap)
    {
        angle = 0f;
        groundGap = 0f;
        TerrainGenerator terrain = TerrainGenerator.Instance;
        if (terrain == null) return false;

        Vector2 centre = (Vector2)transform.position + box.offset;
        float bottom = centre.y - BoxHalf.y;
        float half = BoxHalf.x * 0.84f;

        if (!GroundBelow(terrain, centre.x - half, bottom, out float leftY)) return false;
        if (!GroundBelow(terrain, centre.x + half, bottom, out float rightY)) return false;

        angle = Mathf.Atan2(rightY - leftY, half * 2f) * Mathf.Rad2Deg;
        groundGap = (leftY + rightY) * 0.5f - bottom;
        return true;
    }

    /// <summary>Top of the ground under one tread, searched from a little above the tread to most of a body height below it.</summary>
    private bool GroundBelow(TerrainGenerator terrain, float x, float treadY, out float groundY)
    {
        const float Step = 0.25f;
        float from = treadY + height * 0.6f;
        float to = treadY - height * 0.8f;

        for (float y = from; y >= to; y -= Step)
        {
            if (!terrain.IsSolidAt(new Vector2(x, y))) continue;
            groundY = y;
            return true;
        }

        groundY = 0f;
        return false;
    }

    // =====================================================================
    // Climbing and jumping
    // =====================================================================

    /// <summary>Half the collider's outer size (box plus its rounded corners).</summary>
    private Vector2 BoxHalf => box.size * 0.5f + Vector2.one * box.edgeRadius;

    private static PhysicsMaterial2D TreadMaterial(bool grip)
    {
        if (grip)
        {
            if (gripMaterial == null) gripMaterial = new PhysicsMaterial2D("Tank Grip") { friction = 1f, bounciness = 0f };
            return gripMaterial;
        }
        if (slickMaterial == null) slickMaterial = new PhysicsMaterial2D("Tank Slick") { friction = 0f, bounciness = 0f };
        return slickMaterial;
    }

    /// <summary>Standing on something: a contact pushing up, or the terrain right under the treads.</summary>
    private bool CheckGrounded()
    {
        int count = body.GetContacts(contacts);
        for (int i = 0; i < count; i++)
            if (!contacts[i].collider.isTrigger && contacts[i].normal.y > 0.35f) return true;

        TerrainGenerator terrain = TerrainGenerator.Instance;
        if (terrain == null) return false;
        Vector2 centre = body.position + box.offset;
        Vector2 half = BoxHalf;
        float bottom = centre.y - half.y;
        for (int i = -1; i <= 1; i++)
        {
            float x = centre.x + i * half.x * 0.8f;
            if (terrain.IsSolidAt(new Vector2(x, bottom - 0.6f)) || terrain.IsSolidAt(new Vector2(x, bottom - 0.1f))) return true;
        }
        return false;
    }

    /// <summary>
    /// Looks at the ground just in front of the treads. If it is higher than the tank's bottom, but
    /// not steeper than Tank Max Climb Angle, returns how much higher (the tank gets lifted by that).
    /// A wall that is too steep returns false, and the tank stops against it.
    /// </summary>
    private bool ClimbAhead(float dir, out float rise)
    {
        rise = 0f;
        TerrainGenerator terrain = TerrainGenerator.Instance;
        if (terrain == null) return false;

        Vector2 centre = body.position + box.offset;
        Vector2 half = BoxHalf;
        float bottom = centre.y - half.y;
        float front = centre.x + dir * half.x;
        float slope = Mathf.Tan(Mathf.Clamp(settings.tankMaxClimbAngle, 0f, 85f) * Mathf.Deg2Rad);
        float lookahead = Mathf.Max(1f, half.x * 0.25f);
        float maxStep = half.y * 1.2f;   // never more than most of the tank's height

        float[] probes = { 0.3f, lookahead * 0.5f, lookahead };
        foreach (float k in probes)
        {
            float x = front + dir * k;
            // How high the ground may be at this distance (small pixel steps always pass).
            float allowed = Mathf.Min(maxStep, Mathf.Max(0.75f, (k + half.x * 0.15f) * slope));
            if (terrain.IsSolidAt(new Vector2(x, bottom + allowed + 0.25f))) return false;   // too steep: a wall

            for (float y = bottom + allowed; y >= bottom - 0.25f; y -= 0.25f)
            {
                if (!terrain.IsSolidAt(new Vector2(x, y))) continue;
                rise = Mathf.Max(rise, y + 0.25f - bottom);
                break;
            }
        }
        return rise > 0.1f;
    }

    // =====================================================================
    // Driving and shooting
    // =====================================================================

    private void DriverControls()
    {
        KeyCode vehicleKey = GameSettings.Key(GameAction.Vehicle);
        if (!IsCharacter)
        {
            // A rat in a power-up gets out only next to their parked Rat Tank, straight back into it.
            TankVehicle home = HomeOf(driver);
            bool canLeave = home == null || CloseToHome(driver, EnterArea());
            prompt.SetActive(home != null && canLeave);
            if (home != null && canLeave) prompt.SetText("PRESS " + vehicleKey.ToString().ToUpperInvariant());

            if (Input.GetKeyDown(vehicleKey) && !charging && canLeave)
            {
                CockroachMovement rider = driver;
                Eject(0);
                if (home != null) home.Board(rider);
                prompt.SetActive(false);
                return;
            }
        }

        // Drive.
        driveInput = 0f;
        if (HasLanded)
        {
            if (Input.GetKey(GameSettings.Key(GameAction.MoveLeft))) driveInput -= 1f;
            if (Input.GetKey(GameSettings.Key(GameAction.MoveRight))) driveInput += 1f;
        }
        if (HasLanded && Input.GetKeyDown(GameSettings.Key(GameAction.Jump))) jumpQueued = true;

        if (driveInput != 0f && (driveInput < 0f) != facingLeft)
        {
            facingLeft = driveInput < 0f;
            ApplyFacing();
        }

        // Aim at the mouse. The cannon swings over the top freely, but can't point down into its own
        // treads: it stops Max Depression below the hull's line, which leans with the slope.
        Vector2 toMouse = WeaponFx.MouseWorld() - (Vector2)turret.position;
        float world = Mathf.Atan2(toMouse.y, toMouse.x) * Mathf.Rad2Deg;
        aimAngle = tilt + LimitElevation(Mathf.DeltaAngle(tilt, world), Mathf.Max(0f, settings.tankMaxDepression));

        // Charge and fire.
        if (Input.GetMouseButtonDown(0) && HasLanded) { charging = true; chargeStart = Time.time; }
        if (charging && Input.GetMouseButtonDown(1)) charging = false;   // right-click cancels

        if (charging)
        {
            float charge = Mathf.Clamp01((Time.time - chargeStart) / Mathf.Max(0.1f, settings.tankChargeSeconds));
            PathPreview.ShowPath(BarrelTip(), AimDirection(), 3f + charge * 22f, 1.4f,
                                 Color.Lerp(new Color(1f, 0.85f, 0.2f), new Color(1f, 0.25f, 0.05f), charge), false);

            if (Input.GetMouseButtonUp(0))
            {
                charging = false;
                Fire(Mathf.Lerp(settings.tankMinPower, settings.tankMaxPower, charge));
            }
        }
    }

    /// <summary>
    /// Keeps an angle measured from the hull's line (0 = straight ahead to the right, 180 = to the
    /// left) in the upper half, plus a small dip on each side.
    /// </summary>
    private static float LimitElevation(float relative, float maxDip)
    {
        if (relative >= -maxDip) return relative;              // ahead/up, or a small dip to the right
        if (relative <= -180f + maxDip) return relative;       // a small dip to the left
        return relative > -90f ? -maxDip : -180f + maxDip;     // too far down: stop at the nearer edge
    }

    private Vector2 AimDirection() => new Vector2(Mathf.Cos(aimAngle * Mathf.Deg2Rad), Mathf.Sin(aimAngle * Mathf.Deg2Rad));

    private Vector2 BarrelTip() => (Vector2)barrelPivot.position + AimDirection() * width * look.barrelLength;

    private void Fire(float power)
    {
        if (settings.tankShellPrefab == null)
        {
            Debug.LogWarning("TankVehicle: no Tank Shell Prefab in CrateSettings, so the cannon can't fire.");
            return;
        }

        GameObject shellObject = Instantiate(settings.tankShellPrefab, BarrelTip(), Quaternion.identity);
        Projectile shell = shellObject.GetComponent<Projectile>();
        Collider2D shellCollider = shellObject.GetComponent<Collider2D>();
        if (shellCollider != null) Physics2D.IgnoreCollision(shellCollider, box, true);
        if (shell != null) shell.Launch(AimDirection(), power);

        // Recoil and muzzle smoke.
        body.AddForce(-AimDirection() * power * body.mass * 0.04f, ForceMode2D.Impulse);
        FxPuff.Smoke(BarrelTip(), width * 0.25f);
        WeaponFx.Shake(1.5f, 0.2f);
        if (settings.tankFireSound != null) Sfx.Play(settings.tankFireSound, settings.crateVolume);

        // Reported like a normal shot: the camera follows the shell, and the turn ends when it lands.
        CockroachShooting shooting = driver.GetComponent<CockroachShooting>();
        if (shooting != null) shooting.ReportVehicleShot(shell);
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
            TankVehicle home = HomeOf(candidate);
            if (home != null && home.driver == candidate) home.Park();
            Enter(candidate);
        }
    }

    /// <summary>The player whose turn it is, if they are standing next to the tank and could get in.</summary>
    private CockroachMovement NearbyActivePlayer()
    {
        if (!HasLanded || IsCharacter) return null;

        if (turnManager == null) turnManager = FindFirstObjectByType<TurnManager>();
        CockroachMovement player = turnManager != null ? turnManager.CurrentPlayer : null;
        if (player == null || !player.isMyTurn || !MatchTeam.IsAlive(player)) return null;
        // Already in a vehicle: only a rat in their own Rat Tank may swap.
        bool rat = InHomeTank(player);
        if (IsInside(player) && !rat) return null;

        CockroachShooting shooting = player.GetComponent<CockroachShooting>();
        if (shooting != null && shooting.FiringLocked) return null;

        Bounds area = EnterArea();
        if (rat) return CloseToHome(player, area) ? player : null;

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
        driver = player;
        prompt.SetActive(false);

        CockroachShooting shooting = player.GetComponent<CockroachShooting>();
        if (shooting != null)
        {
            shooting.CancelCharge();
            shooting.InVehicle = true;
        }

        Collider2D mainCollider = player.GetComponent<Collider2D>();
        driverHeight = mainCollider != null ? mainCollider.bounds.size.y : 2f;

        // Hide the cockroach and take it out of the physics: it rides along inside the tank.
        player.ExternalControl = true;
        Rigidbody2D playerBody = player.GetComponent<Rigidbody2D>();
        if (playerBody != null)
        {
            driverBodyType = playerBody.bodyType;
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
            col.isTrigger = true;   // no bumping into the tank from inside
            triggeredColliders.Add(col);
        }

        flag.color = TeamColour(player);
        flag.enabled = look.teamFlag;
        if (settings.tankEnterSound != null && !IsCharacter) Sfx.Play(settings.tankEnterSound, settings.crateVolume);
    }

    /// <summary>Puts the driver back outside, on top of the tank, optionally hurting them.</summary>
    private void Eject(int damage)
    {
        if (driver == null) return;
        CockroachMovement player = driver;
        driver = null;
        if (flag != null) flag.enabled = false;

        foreach (Renderer part in hiddenRenderers) if (part != null) part.enabled = true;
        foreach (Collider2D col in triggeredColliders) if (col != null) col.isTrigger = false;
        hiddenRenderers.Clear();
        triggeredColliders.Clear();

        Vector2 outside = (Vector2)transform.position + Vector2.up * (height * 0.9f);
        Rigidbody2D playerBody = player.GetComponent<Rigidbody2D>();
        if (playerBody != null)
        {
            playerBody.bodyType = driverBodyType;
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

    private static Color TeamColour(CockroachMovement player)
    {
        PlayerLabel label = player.GetComponent<PlayerLabel>();
        return PlayerLabel.GetPlayerColor(label != null ? label.playerNumber : 1);
    }

    // =====================================================================
    // Health and destruction
    // =====================================================================

    /// <summary>Rat Tank: a hit on the tank comes off the rat's own health (bar, "-10" label, death all work).</summary>
    private void HandleCharacterHit(int amount)
    {
        if (owner != null) WeaponFx.Damage(owner, amount, true);
        health.Heal(amount);
    }

    private void UpdateHealthText()
    {
        if (IsCharacter) return;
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
        CockroachMovement rider = driver;
        Eject(withBlast && !IsCharacter ? settings.tankEjectDamage : 0);
        if (!IsCharacter) ReturnHome(rider);   // a rat goes back to their parked Rat Tank

        if (withBlast)
        {
            Explosion.Spawn(settings.tankExplosionPrefab, point, explosion =>
            {
                explosion.maxDamage = settings.tankExplosionDamage;
                explosion.blastRadius = settings.tankExplosionRadius;
                explosion.craterRadius = settings.tankExplosionRadius * 0.8f;
                explosion.maxKnockback = 60f;
            });
            WeaponFx.FireBurst(point, width * 0.6f, 10);
            if (settings.tankDestroyedSound != null) Sfx.Play(settings.tankDestroyedSound, settings.crateVolume);
        }

        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        all.Remove(this);
        if (Current == this) Current = null;
        if (health != null)
        {
            health.OnDeath -= HandleDestroyed;
            health.OnDamaged -= HandleCharacterHit;
        }
        healthText?.Destroy();
        prompt?.Destroy();
        Eject(0);
    }
}
