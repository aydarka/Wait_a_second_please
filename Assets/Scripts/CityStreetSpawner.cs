using System.Collections.Generic;
using UnityEngine;

// Builds an endless noir street around the player from recycled segments of unit cubes:
// road, pavements, building fronts with setbacks, side alleys, bridges, fire escapes, street lamps,
// and the cover enemies hide behind — cars, barriers, door niches, balconies — each with an EnemySpot.
// The NoirCity shader turns each cube's scale into windows and inked edges, so pieces need no own meshes.
// Cover stops bullets (StreetCover); the road, pavements and landings only hold fallen bodies, hats and guns (StreetGround).
[DisallowMultipleComponent]
public sealed class CityStreetSpawner : MonoBehaviour
{
    // What a piece is to physics.
    private enum PieceCollision
    {
        None,
        // Holds bodies and props; bullets and the enemies' line of fire pass through.
        Ground,
        // Stops bullets and blocks the line of fire.
        Cover
    }

    [SerializeField] private Transform player;

    [Header("Materials")]
    [SerializeField, Tooltip("Facades and bridges: windows and inked edges.")]
    private Material buildingMaterial;
    [SerializeField, Tooltip("Barriers, parapets, niches, fire escapes: inked edges, no windows.")]
    private Material propMaterial;
    [SerializeField, Tooltip("Road and pavements: plain ink.")] private Material groundMaterial;
    [SerializeField, Tooltip("Kerbs and road markings: plain paper.")] private Material lineMaterial;
    [SerializeField, Tooltip("Lamp posts and arms: thin inked outline.")] private Material poleMaterial;
    [SerializeField, Tooltip("Lamp heads: bright paper that blooms.")] private Material bulbMaterial;
    [SerializeField, Tooltip("Lit doorways and balcony windows behind enemies.")] private Material lightPanelMaterial;
    [SerializeField, Tooltip("Light pools and wet streaks on the road.")] private Material lightPoolMaterial;
    [SerializeField, Tooltip("Parked cars: inked rim instead of box edges.")] private Material carMaterial;
    [SerializeField] private Mesh carMesh;

    [Header("Street")]
    [SerializeField, Min(1f)] private float segmentLength = 12f;
    [SerializeField, Min(0f)] private float distanceAhead = 130f;
    [SerializeField, Min(0f), Tooltip("Street kept behind the camera, metres. The camera never looks back, so this is only a margin.")]
    private float distanceBehind = 2f;
    [SerializeField, Min(0.5f)] private float roadHalfWidth = 5f;
    [SerializeField, Min(0f)] private float pavementWidth = 3f;
    [SerializeField, Min(0f)] private float pavementHeight = 0.15f;
    [SerializeField, Min(0f), Tooltip("Cover never reaches closer than this to the middle of the road, metres.")]
    private float clearLane = 2.5f;
    [SerializeField, Tooltip("Layer of everything that stops a bullet; enemies line-cast against it before shooting.")]
    private string coverLayerName = "StreetCover";
    [SerializeField, Tooltip("Layer of the road, pavements, alley floors and fire-escape landings: holds fallen bodies and props, lets bullets through.")]
    private string groundLayerName = "StreetGround";
    [SerializeField, Tooltip("Distances before a spot (min, max) the player must see an enemy from when it steps out, metres.")]
    private Vector2 spotViewDistances = new Vector2(20f, 35f);

    [Header("Buildings")]
    [SerializeField] private Vector2 buildingHeight = new Vector2(10f, 30f);
    [SerializeField] private Vector2 buildingDepth = new Vector2(8f, 16f);
    [SerializeField, Range(0f, 1f)] private float setbackChance = 0.4f;
    [SerializeField, Range(0f, 1f), Tooltip("Chance that a side opens into an alley in a segment.")]
    private float alleyChance = 0.12f;
    [SerializeField, Range(0f, 1f)] private float bridgeChance = 0.12f;
    [SerializeField, Range(0f, 1f)] private float fireEscapeChance = 0.3f;
    [SerializeField, Min(1)] private int fireEscapeFloors = 4;
    [SerializeField, Min(0.5f), Tooltip("Matches the window rows of the building material.")]
    private float floorHeight = 3.2f;
    [SerializeField, Min(0f), Tooltip("Height of the first upper floor, matches the ground-floor margin.")]
    private float firstFloor = 3.5f;

    [Header("Cover")]
    [SerializeField, Range(0f, 1f)] private float parkedCarChance = 0.45f;
    [SerializeField, Range(0f, 1f), Tooltip("Share of cars left at an angle instead of parked along the kerb.")]
    private float abandonedCarShare = 0.25f;
    [SerializeField, Tooltip("Middle of the hood (x) and of the boot (y) along the car, metres from its middle.")]
    private Vector2 carHoodAndBootCentre = new Vector2(1.4f, -1.8f);
    [SerializeField, Tooltip("Top of the hood (x) and of the boot (y) above the road, metres.")]
    private Vector2 carHoodAndBootHeight = new Vector2(1.11f, 0.96f);
    [SerializeField, Tooltip("Length of the hood (x) and of the boot (y); the cabin fills the rest.")]
    private Vector2 carHoodAndBootLength = new Vector2(1.6f, 0.8f);
    [SerializeField, Tooltip("Angle of an abandoned car to the street (min, max), degrees; near 90 shows its side to the player.")]
    private Vector2 abandonedCarAngle = new Vector2(60f, 80f);
    [SerializeField, Min(0f), Tooltip("Sideways step from behind a car parked along the kerb out to a clear line of fire.")]
    private float carEdgeStep = 1.4f;
    [SerializeField, Range(0f, 1f)] private float barrierChance = 0.2f;
    [SerializeField, Range(0f, 1f)] private float doorChance = 0.35f;
    [SerializeField, Range(0f, 1f)] private float balconyChance = 0.4f;
    [SerializeField, Min(1)] private int balconyFloors = 3;

    [Header("Lamps")]
    [SerializeField, Min(1), Tooltip("Lamps alternate sides, one every this many segments.")]
    private int lampEverySegments = 1;
    [SerializeField, Min(1f)] private float lampHeight = 5.5f;
    [SerializeField, Min(0f)] private float lampArm = 1.5f;
    [SerializeField] private Vector2 poolSize = new Vector2(5f, 3.4f);

    [Header("Light at the end of the street")]
    [SerializeField, Tooltip("A white glow at the vanishing point that silhouettes enemies on the road. Empty to skip.")]
    private Material backlightMaterial;
    [SerializeField, Min(0f)] private float backlightDistance = 150f;
    [SerializeField] private Vector2 backlightSize = new Vector2(30f, 14f);

    private sealed class Segment
    {
        public Transform Root;
        public float StartZ;
        public readonly List<Transform> Pieces = new List<Transform>();
        public readonly List<EnemySpot> Spots = new List<EnemySpot>();
        public int Used;
        public int UsedSpots;
    }

    // The enemy's body, measured on the enemy prefab with the feet at zero: hat top 2.0 m standing and 1.35 m
    // crouched behind low cover; head, chest, waist and knees for the visibility rays; shoulder for the gun arm.
    private const float BodyRadius = 0.25f;
    private const float BodyBottom = 0.3f;
    private const float StandingTop = 2f;
    private const float CrouchingTop = 1.35f;
    private const float ShoulderHeight = 1.43f;
    private const float ArmReach = 0.9f;
    private const float ArmRadius = 0.1f;
    private static readonly float[] BodyPoints = { 1.78f, 1.28f, 0.94f, 0.5f };
    // Feet higher than this above the street make a raised spot (bridge, balcony, landing): the whole body must show.
    private const float RaisedFeet = 1f;
    // Clear height a standing enemy needs over the feet, with a margin.
    private const float HeadRoom = 2.2f;

    private const float DeckDepth = 3f;
    private const float DeckThickness = 1.3f;
    // How far beyond the deck along the street balconies and fire escapes keep their height limit.
    private const float DeckMargin = 0.5f;

    private readonly List<BoxCollider> colliderBuffer = new List<BoxCollider>();
    private readonly Queue<Segment> activeSegments = new Queue<Segment>();
    private readonly Stack<Segment> spareSegments = new Stack<Segment>();
    private Mesh cubeMesh;
    private Mesh quadMesh;
    private Vector3 carCentre;
    private Vector3 carHalfSize;
    private Transform backlight;
    private int coverLayer;
    private int groundLayer;
    private float viewHeight;
    // The bridge planned for the segment being laid out: its span along the street and its height.
    private bool hasDeck;
    private Vector2 deckZ;
    private float deckBottom;
    private float deckTop;
    private float nextSegmentZ;
    private int segmentIndex;
    private bool configurationValid;

    private void Awake()
    {
        if (player == null && Camera.main != null) player = Camera.main.transform;
        configurationValid = player != null && buildingMaterial != null && propMaterial != null &&
            groundMaterial != null && lineMaterial != null && poleMaterial != null && bulbMaterial != null &&
            lightPanelMaterial != null && lightPoolMaterial != null;
        if (!configurationValid)
        {
            Debug.LogError("CityStreetSpawner requires a player and all street materials.", this);
            return;
        }
        cubeMesh = BorrowPrimitiveMesh(PrimitiveType.Cube);
        quadMesh = BorrowPrimitiveMesh(PrimitiveType.Quad);
        coverLayer = FindLayer(coverLayerName, "cover");
        groundLayer = FindLayer(groundLayerName, "ground");
        // The camera's resting height: where the player looks from when nothing is dodged.
        viewHeight = player.position.y;
        if (carMesh != null)
        {
            // The car model's pivot is off its middle; placement works from the mesh bounds instead.
            carCentre = carMesh.bounds.center;
            carHalfSize = carMesh.bounds.extents;
        }
        if (backlightMaterial != null)
        {
            backlight = CreatePiece(transform, quadMesh, backlightMaterial).transform;
            backlight.name = "Street End Light";
            backlight.localScale = new Vector3(backlightSize.x, backlightSize.y, 1f);
        }
    }

    private void OnEnable()
    {
        if (!configurationValid) return;
        nextSegmentZ = Mathf.Floor((player.position.z - distanceBehind) / segmentLength) * segmentLength;
        MaintainStreet();
    }

    private void LateUpdate()
    {
        if (configurationValid && player != null)
            MaintainStreet();
    }

    private void OnDisable()
    {
        while (activeSegments.Count > 0)
            Recycle(activeSegments.Dequeue());
    }

    private void MaintainStreet()
    {
        float playerZ = player.position.z;
        while (activeSegments.Count > 0 && activeSegments.Peek().StartZ + segmentLength < playerZ - distanceBehind)
            Recycle(activeSegments.Dequeue());

        // Skip segments the player jumped past instead of building a long trail behind them.
        float firstNeeded = Mathf.Floor((playerZ - distanceBehind) / segmentLength) * segmentLength;
        if (nextSegmentZ < firstNeeded) nextSegmentZ = firstNeeded;

        while (nextSegmentZ < playerZ + distanceAhead)
        {
            Segment segment = spareSegments.Count > 0 ? spareSegments.Pop() : CreateSegment();
            segment.StartZ = nextSegmentZ;
            segment.Root.gameObject.SetActive(true);
            Layout(segment, segmentIndex++);
            activeSegments.Enqueue(segment);
            nextSegmentZ += segmentLength;
        }

        if (backlight != null)
            backlight.SetPositionAndRotation(new Vector3(0f, backlightSize.y * 0.5f, playerZ + backlightDistance), Quaternion.identity);
    }

    private Segment CreateSegment()
    {
        var root = new GameObject("Street Segment");
        root.transform.SetParent(transform, false);
        return new Segment { Root = root.transform };
    }

    private void Recycle(Segment segment)
    {
        segment.Root.gameObject.SetActive(false);
        spareSegments.Push(segment);
    }

    private void Layout(Segment segment, int index)
    {
        segment.Used = 0;
        segment.UsedSpots = 0;
        float z0 = segment.StartZ;
        float zMid = z0 + segmentLength * 0.5f;
        float frontX = roadHalfWidth + pavementWidth;

        Ground(segment, new Vector3(0f, -0.25f, zMid), new Vector3(roadHalfWidth * 2f, 0.5f, segmentLength));
        Cube(segment, lineMaterial, new Vector3(0f, 0.005f, zMid), new Vector3(0.15f, 0.01f, segmentLength * 0.3f));
        for (int side = -1; side <= 1; side += 2)
        {
            // The pavement runs a metre under the buildings so recessed fronts never show a gap.
            Ground(segment, new Vector3(side * (roadHalfWidth + (pavementWidth + 1f) * 0.5f), pavementHeight - 0.4f, zMid),
                new Vector3(pavementWidth + 1f, 0.8f, segmentLength));
            // The kerb stands a centimetre proud of the pavement's side: in one plane the white kerb
            // and the black pavement would fight and flicker.
            Cube(segment, lineMaterial, new Vector3(side * (roadHalfWidth + 0.05f), (pavementHeight + 0.01f) * 0.5f, zMid),
                new Vector3(0.12f, pavementHeight + 0.01f, segmentLength));
        }

        // The bridge is chosen before the sides, so balconies and fire escapes keep clear of its deck.
        // An alley on either side still cancels it.
        hasDeck = Random.value < bridgeChance;
        float deckY = Random.Range(8f, 13f);
        deckZ = new Vector2(zMid - DeckDepth * 0.5f, zMid + DeckDepth * 0.5f);
        deckBottom = deckY - DeckThickness * 0.5f;
        deckTop = deckY + DeckThickness * 0.5f;
        bool leftWall = LayoutSide(segment, -1f, z0, frontX);
        bool rightWall = LayoutSide(segment, 1f, z0, frontX);
        if (hasDeck && leftWall && rightWall)
            LayoutBridge(segment, zMid, frontX, deckY);

        bool lampHere = index % lampEverySegments == 0;
        float lampSide = (index / lampEverySegments) % 2 == 0 ? -1f : 1f;
        if (lampHere)
            LayoutLamp(segment, lampSide, z0 + 2f);
        for (int side = -1; side <= 1; side += 2)
            LayoutRoadCover(segment, side, z0);

        for (int i = segment.Used; i < segment.Pieces.Count; i++)
            segment.Pieces[i].gameObject.SetActive(false);
        for (int i = segment.UsedSpots; i < segment.Spots.Count; i++)
            segment.Spots[i].gameObject.SetActive(false);
        ActivateSpots(segment);
    }

    // Returns whether this side has a continuous wall along the segment (bridges need one on both sides).
    private bool LayoutSide(Segment segment, float side, float z0, float frontX)
    {
        float z1 = z0 + segmentLength;
        if (Random.value < alleyChance)
        {
            // An alley: the street wall opens and a far facade closes the view a few metres in.
            float depth = Random.Range(buildingDepth.x, buildingDepth.y);
            float height = Random.Range(buildingHeight.x, buildingHeight.y);
            float inner = frontX + Random.Range(10f, 16f);
            Solid(segment, buildingMaterial, new Vector3(side * (inner + depth * 0.5f), height * 0.5f, z0 + segmentLength * 0.5f),
                new Vector3(depth, height, segmentLength));
            // A floor from the end of the pavement to under the far facade, so a hat or a gun thrown off the
            // pavement lands instead of falling through. Ink on the black fog, it is not seen.
            float floorStart = frontX + 1f;
            float floorWidth = inner + 1f - floorStart;
            Ground(segment, new Vector3(side * (floorStart + floorWidth * 0.5f), pavementHeight - 0.4f, z0 + segmentLength * 0.5f),
                new Vector3(floorWidth, 0.8f, segmentLength));
            return false;
        }

        int count = Random.value < 0.55f ? 1 : 2;
        float cursor = z0;
        for (int i = 0; i < count; i++)
        {
            float length = i == count - 1 ? z1 - cursor : Random.Range(0.35f, 0.65f) * segmentLength;
            float depth = Random.Range(buildingDepth.x, buildingDepth.y);
            float height = Random.Range(buildingHeight.x, buildingHeight.y);
            float inner = frontX + Random.Range(0f, 0.6f);
            float zCentre = cursor + length * 0.5f;
            Solid(segment, buildingMaterial, new Vector3(side * (inner + depth * 0.5f), height * 0.5f, zCentre),
                new Vector3(depth, height, length));

            if (Random.value < setbackChance)
            {
                float inset = Random.Range(1.5f, 3f);
                float extra = Random.Range(4f, 12f);
                Solid(segment, buildingMaterial, new Vector3(side * (inner + inset + (depth - inset) * 0.5f), height + extra * 0.5f, zCentre),
                    new Vector3(depth - inset, extra, Mathf.Max(2f, length - inset)));
            }

            bool fireEscape = length >= 5f && Random.value < fireEscapeChance && LayoutFireEscape(segment, side, inner, zCentre, height);
            if (!fireEscape && length >= 4f && height > firstFloor + floorHeight && Random.value < balconyChance)
                LayoutBalcony(segment, side, inner, zCentre + Random.Range(-0.3f, 0.3f) * (length - 3f), height);
            if (length >= 4f && Random.value < doorChance)
                LayoutDoor(segment, side, inner, zCentre + Random.Range(-0.3f, 0.3f) * (length - 3f));
            cursor += length;
        }
        return true;
    }

    // Platforms, rails and ladders thin enough that the inked edges draw them as white lines.
    // Returns false when there is no room for even one landing (under a low bridge).
    private bool LayoutFireEscape(Segment segment, float side, float facadeX, float zCentre, float height)
    {
        const float platformDepth = 1.1f;
        const float platformLength = 3.2f;
        int floors = Mathf.Min(fireEscapeFloors, Mathf.FloorToInt((height - firstFloor - 1f) / floorHeight));
        // Under the bridge deck the stairs stop a full body height below it.
        if (UnderDeck(zCentre - platformLength * 0.5f, zCentre + platformLength * 0.5f))
            floors = Mathf.Min(floors, Mathf.FloorToInt((deckBottom - HeadRoom - firstFloor - 0.2f) / floorHeight) + 1);
        if (floors < 1) return false;
        float platformX = side * (facadeX - platformDepth * 0.5f);
        float ladderRun = platformLength - 0.6f;
        float ladderLength = Mathf.Sqrt(ladderRun * ladderRun + floorHeight * floorHeight);
        float ladderAngle = Mathf.Atan2(floorHeight, ladderRun) * Mathf.Rad2Deg;
        for (int k = 0; k < floors; k++)
        {
            float y = firstFloor + 0.2f + k * floorHeight;
            // The landing holds a fallen body; rails and ladders stay without colliders so bodies do not snag on them.
            Place(segment, cubeMesh, propMaterial, new Vector3(platformX, y, zCentre), Quaternion.identity,
                new Vector3(platformDepth, 0.08f, platformLength), PieceCollision.Ground);
            Cube(segment, propMaterial, new Vector3(side * (facadeX - platformDepth + 0.03f), y + 1f, zCentre),
                new Vector3(0.05f, 0.05f, platformLength));
            // An open perch: the rail is no cover, but an enemy up here is framed by the lattice.
            if (k < 2) Spot(segment, new Vector3(platformX, y + 0.04f, zCentre + (k == 0 ? 0.9f : -0.9f)), EnemyCover.None, Vector3.zero, 0f);
            if (k == floors - 1) continue;
            float slope = k % 2 == 0 ? ladderAngle : -ladderAngle;
            Cube(segment, propMaterial, new Vector3(platformX, y + floorHeight * 0.5f, zCentre),
                new Vector3(0.5f, 0.05f, ladderLength), Quaternion.Euler(-slope, 0f, 0f));
        }
        return true;
    }

    // Whether a facade fitting spanning these z along the street sits under or beside this segment's bridge deck.
    private bool UnderDeck(float zFrom, float zTo)
    {
        return hasDeck && zTo > deckZ.x - DeckMargin && zFrom < deckZ.y + DeckMargin;
    }

    // A balcony with an open railing in front of a lit window: the enemy stands there in full, a black figure on paper.
    private void LayoutBalcony(Segment segment, float side, float facadeX, float z, float height)
    {
        const float depth = 1.2f;
        const float length = 2.4f;
        int floors = Mathf.Clamp(Mathf.FloorToInt((height - firstFloor) / floorHeight), 1, balconyFloors);
        // The slab sits just under a window row. Beside a bridge only floors with a full body height under
        // the deck, or above it, will do.
        bool underDeck = UnderDeck(z - length * 0.5f, z + length * 0.5f);
        int allowed = 0;
        int floor = -1;
        for (int f = 0; f < floors; f++)
        {
            float top = firstFloor + f * floorHeight + 0.65f;
            if (underDeck && top + HeadRoom > deckBottom && top - 0.16f < deckTop) continue;
            // Pick one of the allowed floors with equal chance.
            if (Random.Range(0, ++allowed) == 0) floor = f;
        }
        if (floor < 0) return;

        float slabTop = firstFloor + floor * floorHeight + 0.65f;
        float x = side * (facadeX - depth * 0.5f);
        Solid(segment, propMaterial, new Vector3(x, slabTop - 0.08f, z), new Vector3(depth, 0.16f, length));
        float frontX = side * (facadeX - depth + RailBar * 0.5f);
        Railing(segment, new Vector3(frontX, slabTop, z - length * 0.5f + RailBar * 0.5f),
            new Vector3(frontX, slabTop, z + length * 0.5f - RailBar * 0.5f), true, true);
        // The end railings start behind the front one, so no two rails share faces.
        for (int end = -1; end <= 1; end += 2)
        {
            float endZ = z + end * (length * 0.5f - RailBar * 0.5f);
            Railing(segment, new Vector3(frontX + side * RailBar, slabTop, endZ), new Vector3(side * facadeX, slabTop, endZ), false, true);
        }
        Cube(segment, lightPanelMaterial, new Vector3(side * (facadeX - 0.02f), slabTop + 1.1f, z), new Vector3(0.04f, 2.2f, 1.3f));
        // Near the front railing and the end that faces the player, so the street sees the enemy from head to knees.
        Spot(segment, new Vector3(side * (facadeX - depth + 0.4f), slabTop, z - length * 0.5f + 0.6f), EnemyCover.None, Vector3.zero, 0f);
    }

    private const float RailHeight = 1.05f;
    private const float RailBar = 0.05f;
    private const float RailPost = 0.04f;
    private const float RailPostSpacing = 1.2f;

    // An open railing along x or z from one foot point to another: a top and a middle rail that catch a falling body
    // (ground layer, bullets pass), and posts thinner than the rails so where they cross no faces are shared.
    private void Railing(Segment segment, Vector3 from, Vector3 to, bool postAtStart, bool postAtEnd)
    {
        Vector3 along = to - from;
        float length = along.magnitude;
        if (length < 0.01f) return;
        bool alongX = Mathf.Abs(along.x) > Mathf.Abs(along.z);
        Vector3 railScale = alongX ? new Vector3(length, RailBar, RailBar) : new Vector3(RailBar, RailBar, length);
        Vector3 middle = (from + to) * 0.5f;
        Place(segment, cubeMesh, propMaterial, middle + Vector3.up * (RailHeight - RailBar * 0.5f), Quaternion.identity, railScale,
            PieceCollision.Ground);
        Place(segment, cubeMesh, propMaterial, middle + Vector3.up * (RailHeight * 0.5f), Quaternion.identity, railScale,
            PieceCollision.Ground);
        int gaps = Mathf.Max(1, Mathf.RoundToInt(length / RailPostSpacing));
        float postHeight = RailHeight - RailBar;
        for (int i = 0; i <= gaps; i++)
        {
            if ((i == 0 && !postAtStart) || (i == gaps && !postAtEnd)) continue;
            Vector3 foot = Vector3.Lerp(from, to, i / (float)gaps);
            Cube(segment, propMaterial, foot + Vector3.up * (postHeight * 0.5f), new Vector3(RailPost, postHeight, RailPost));
        }
    }

    // A doorway niche between two piers, lit from inside; the enemy waits in the shadow of the nearer pier.
    private void LayoutDoor(Segment segment, float side, float facadeX, float z)
    {
        const float pierDepth = 0.8f;
        const float pierWidth = 0.5f;
        const float opening = 1.4f;
        // 2.45 m clear above the pavement: an enemy with a hat is 2.0 m tall.
        const float doorHeight = 2.6f;
        float pierX = side * (facadeX - pierDepth * 0.5f);
        for (int end = -1; end <= 1; end += 2)
            Solid(segment, propMaterial, new Vector3(pierX, (doorHeight + 0.35f) * 0.5f, z + end * (opening + pierWidth) * 0.5f),
                new Vector3(pierDepth, doorHeight + 0.35f, pierWidth));
        Solid(segment, propMaterial, new Vector3(pierX, doorHeight + 0.175f, z), new Vector3(pierDepth, 0.35f, opening));
        Cube(segment, lightPanelMaterial, new Vector3(side * (facadeX - 0.02f), doorHeight * 0.5f + pavementHeight, z),
            new Vector3(0.04f, doorHeight - pavementHeight, opening));
        // Steps out past the pier fronts towards the road to shoot.
        Spot(segment, new Vector3(side * (facadeX - 0.3f), pavementHeight, z - opening * 0.25f),
            EnemyCover.Edge, new Vector3(-side * pierDepth, 0f, 0f), 0f);
    }

    // A footbridge across the street with open railings: an enemy up there is seen in full against the sky.
    private void LayoutBridge(Segment segment, float z, float frontX, float y)
    {
        float span = frontX * 2f + 2f;
        Solid(segment, buildingMaterial, new Vector3(0f, y, z), new Vector3(span, DeckThickness, DeckDepth));
        float top = y + DeckThickness * 0.5f;
        for (int end = -1; end <= 1; end += 2)
        {
            float railZ = z + end * (DeckDepth * 0.5f - RailBar * 0.5f);
            Railing(segment, new Vector3(-frontX, top, railZ), new Vector3(frontX, top, railZ), true, true);
        }
        // Close behind the railing on the player's side, so the deck's edge hides no more than the feet.
        Spot(segment, new Vector3(Random.Range(-frontX + 1f, frontX - 1f), top, z - DeckDepth * 0.5f + 0.45f),
            EnemyCover.None, Vector3.zero, 0f);
    }

    // Cars and barriers along the kerb on one side of the road, never inside the player's lane.
    private void LayoutRoadCover(Segment segment, float side, float z0)
    {
        float z = z0 + Random.Range(3f, segmentLength - 3f);
        if (carMesh != null && Random.value < parkedCarChance)
        {
            if (Random.value < abandonedCarShare)
            {
                // Left across the shoulder, nose to the kerb: seen side-on, so the hood or the boot is low cover.
                float angle = Random.Range(abandonedCarAngle.x, abandonedCarAngle.y);
                float yaw = side * angle + (Random.value < 0.5f ? 0f : 180f);
                float reach = carHalfSize.z * Mathf.Sin(angle * Mathf.Deg2Rad) + carHalfSize.x * Mathf.Cos(angle * Mathf.Deg2Rad);
                float x = side * Mathf.Max(clearLane + reach, roadHalfWidth - reach * 0.6f);
                var groundCentre = new Vector3(x, 0f, z);
                Car(segment, groundCentre, yaw);
                // Crouch behind the end nearer the middle of the road: the line of fire to the player drifts
                // that way, so the cabin stays out of it and the barrel at 1.25 m clears the hood or boot.
                Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
                Vector3 hoodOffset = rotation * new Vector3(0f, 0f, carHoodAndBootCentre.x);
                Vector3 bootOffset = rotation * new Vector3(0f, 0f, carHoodAndBootCentre.y);
                bool behindHood = Mathf.Abs(x + hoodOffset.x) < Mathf.Abs(x + bootOffset.x);
                Vector3 alongEnd = behindHood ? hoodOffset : bootOffset;
                Vector3 farSide = rotation * Vector3.right;
                if (farSide.z < 0f) farSide = -farSide;
                Vector3 feet = groundCentre + alongEnd + farSide * (carHalfSize.x + 0.45f);
                Spot(segment, new Vector3(feet.x, 0f, feet.z), EnemyCover.Low, Vector3.zero,
                    behindHood ? carHoodAndBootHeight.x : carHoodAndBootHeight.y);
            }
            else
            {
                // Parked along the kerb: seen end-on, the cabin hides a standing enemy, who steps out to the road side.
                float x = side * (roadHalfWidth - 0.2f - carHalfSize.x);
                Car(segment, new Vector3(x, 0f, z), Random.value < 0.5f ? 0f : 180f);
                Spot(segment, new Vector3(x + side * 0.2f, 0f, z + carHalfSize.z + 0.45f),
                    EnemyCover.Edge, new Vector3(-side * carEdgeStep, 0f, 0f), 0f);
            }
        }
        else if (Random.value < barrierChance)
        {
            // A concrete block across the shoulder, square to the player: low cover.
            float x = side * (clearLane + 1.2f);
            Solid(segment, propMaterial, new Vector3(x, 0.45f, z), new Vector3(2f, 0.9f, 0.6f));
            Spot(segment, new Vector3(x, 0f, z + 0.75f), EnemyCover.Low, Vector3.zero, 0.9f);
        }
    }

    private void LayoutLamp(Segment segment, float side, float z)
    {
        float poleX = side * (roadHalfWidth + 0.45f);
        float headX = poleX - side * (lampArm - 0.1f);
        Cube(segment, poleMaterial, new Vector3(poleX, lampHeight * 0.5f, z), new Vector3(0.14f, lampHeight, 0.14f));
        Cube(segment, poleMaterial, new Vector3(poleX - side * lampArm * 0.5f, lampHeight, z), new Vector3(lampArm, 0.1f, 0.1f));
        Cube(segment, bulbMaterial, new Vector3(headX, lampHeight - 0.12f, z), new Vector3(0.4f, 0.2f, 0.4f));

        float poolX = headX - side * 0.3f;
        Quad(segment, new Vector3(poolX, 0.012f, z), new Vector2(poolSize.x, poolSize.y));
        // Wet streaks run from the pool towards the approaching player, thinning out.
        for (int i = 0; i < 3; i++)
            Quad(segment, new Vector3(poolX, 0.012f, z - poolSize.y * 0.5f - 1.6f - i * 2.4f),
                new Vector2(0.55f - i * 0.12f, 1.3f + i * 0.5f));
    }

    private void Car(Segment segment, Vector3 groundCentre, float yaw)
    {
        Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
        // Put the middle of the body on groundCentre and the wheels on the road.
        Vector3 offset = rotation * new Vector3(-carCentre.x, 0f, -carCentre.z);
        offset.y = carHalfSize.y - carCentre.y;
        Place(segment, carMesh, carMaterial, groundCentre + offset, rotation, Vector3.one, PieceCollision.Cover);
    }

    private void Cube(Segment segment, Material material, Vector3 position, Vector3 scale)
    {
        Cube(segment, material, position, scale, Quaternion.identity);
    }

    private void Cube(Segment segment, Material material, Vector3 position, Vector3 scale, Quaternion rotation)
    {
        Place(segment, cubeMesh, material, position, rotation, scale, PieceCollision.None);
    }

    // A cube that stops bullets and blocks the enemies' line of fire.
    private void Solid(Segment segment, Material material, Vector3 position, Vector3 scale)
    {
        Place(segment, cubeMesh, material, position, Quaternion.identity, scale, PieceCollision.Cover);
    }

    // A block of road or pavement that fallen bodies and props lie on.
    private void Ground(Segment segment, Vector3 position, Vector3 scale)
    {
        Place(segment, cubeMesh, groundMaterial, position, Quaternion.identity, scale, PieceCollision.Ground);
    }

    private void Quad(Segment segment, Vector3 position, Vector2 size)
    {
        Place(segment, quadMesh, lightPoolMaterial, position, Quaternion.Euler(90f, 0f, 0f), new Vector3(size.x, size.y, 1f),
            PieceCollision.None);
    }

    private void Spot(Segment segment, Vector3 feet, EnemyCover cover, Vector3 offsetToExposed, float coverHeight)
    {
        EnemySpot spot;
        if (segment.UsedSpots < segment.Spots.Count)
        {
            spot = segment.Spots[segment.UsedSpots];
        }
        else
        {
            spot = new GameObject("Enemy Spot").AddComponent<EnemySpot>();
            spot.transform.SetParent(segment.Root, false);
            segment.Spots.Add(spot);
        }
        segment.UsedSpots++;
        // Switched off until the whole segment stands and the spot passes its checks (ActivateSpots);
        // re-enabling then re-registers it and frees it for a new enemy.
        spot.gameObject.SetActive(false);
        spot.transform.position = feet;
        spot.SetCover(cover, offsetToExposed, coverHeight);
    }

    // Spots rejected because an enemy there would stand in geometry or stay hidden when it steps out.
    public int RejectedSpots { get; private set; }

    private void ActivateSpots(Segment segment)
    {
        if (segment.UsedSpots == 0) return;
        // The pieces just moved; queries must see them where they are now.
        Physics.SyncTransforms();
        for (int i = 0; i < segment.UsedSpots; i++)
        {
            EnemySpot spot = segment.Spots[i];
            bool fits = SpotFits(spot);
            if (!fits) RejectedSpots++;
            spot.gameObject.SetActive(fits);
        }
    }

    // An enemy's body must not touch anything while hidden or stepped out, its gun arm must not go into cover,
    // and once out it must show to the street: from head to knees on a raised spot, to the waist beside an edge,
    // head and chest over low cover on the ground (its legs are behind the car or block by design).
    private bool SpotFits(EnemySpot spot)
    {
        int cover = 1 << coverLayer;
        int solid = cover | (1 << groundLayer);
        Vector3 hidden = spot.HiddenPosition;
        Vector3 exposed = spot.ExposedPosition;
        if (BodyHits(hidden, spot.Cover == EnemyCover.Low ? CrouchingTop : StandingTop, solid) || BodyHits(exposed, StandingTop, solid))
            return false;

        int points = exposed.y > RaisedFeet ? BodyPoints.Length : spot.Cover == EnemyCover.Low ? 2 : 3;
        for (int v = 0; v < 2; v++)
        {
            var eye = new Vector3(0f, viewHeight, exposed.z - (v == 0 ? spotViewDistances.x : spotViewDistances.y));
            for (int p = 0; p < points; p++)
                if (Physics.Linecast(eye, exposed + Vector3.up * BodyPoints[p], cover, QueryTriggerInteraction.Ignore))
                    return false;
            Vector3 shoulder = exposed + Vector3.up * ShoulderHeight;
            Vector3 aim = Vector3.ProjectOnPlane(eye - shoulder, Vector3.up).normalized;
            if (Physics.CheckCapsule(shoulder, shoulder + aim * ArmReach, ArmRadius, cover, QueryTriggerInteraction.Ignore))
                return false;
        }
        return true;
    }

    private static bool BodyHits(Vector3 feet, float top, int mask)
    {
        return Physics.CheckCapsule(feet + Vector3.up * (BodyBottom + BodyRadius), feet + Vector3.up * (top - BodyRadius),
            BodyRadius, mask, QueryTriggerInteraction.Ignore);
    }

    private void Place(Segment segment, Mesh mesh, Material material, Vector3 position, Quaternion rotation, Vector3 scale,
        PieceCollision collision)
    {
        Transform piece;
        if (segment.Used < segment.Pieces.Count)
        {
            piece = segment.Pieces[segment.Used];
            piece.GetComponent<MeshFilter>().sharedMesh = mesh;
            piece.GetComponent<MeshRenderer>().sharedMaterial = material;
        }
        else
        {
            piece = CreatePiece(segment.Root, mesh, material).transform;
            segment.Pieces.Add(piece);
        }
        segment.Used++;
        piece.gameObject.SetActive(true);
        piece.SetPositionAndRotation(position, rotation);
        piece.localScale = scale;

        // Pieces swap roles between layouts, so the colliders follow whatever mesh the piece shows now.
        piece.GetComponents(colliderBuffer);
        int needed = collision == PieceCollision.None ? 0 : mesh == carMesh ? 3 : 1;
        while (colliderBuffer.Count < needed)
            colliderBuffer.Add(piece.gameObject.AddComponent<BoxCollider>());
        for (int i = 0; i < colliderBuffer.Count; i++)
            colliderBuffer[i].enabled = i < needed;
        if (needed == 1)
        {
            colliderBuffer[0].center = mesh.bounds.center;
            colliderBuffer[0].size = mesh.bounds.size;
        }
        else if (needed == 3)
        {
            FitCarColliders(colliderBuffer);
        }
        piece.gameObject.layer = collision == PieceCollision.Cover ? coverLayer
            : collision == PieceCollision.Ground ? groundLayer : 0;
    }

    private int FindLayer(string layerName, string role)
    {
        int layer = LayerMask.NameToLayer(layerName);
        if (layer >= 0) return layer;
        Debug.LogWarning("CityStreetSpawner: layer '" + layerName + "' is missing; " + role + " colliders stay on Default.", this);
        return 0;
    }

    // The car's bounding box would block everything under the cabin roof, hiding a barrel raised over the hood.
    // Three boxes follow the profile instead: hood, cabin, boot, each a little under the real top.
    private void FitCarColliders(List<BoxCollider> boxes)
    {
        const float margin = 0.03f;
        float floor = carCentre.y - carHalfSize.y;
        float width = carHalfSize.x * 2f;
        float hoodStart = carHoodAndBootCentre.x - carHoodAndBootLength.x * 0.5f;
        float bootEnd = carHoodAndBootCentre.y + carHoodAndBootLength.y * 0.5f;
        float cabinHeight = carHalfSize.y * 2f;
        SetBox(boxes[0], carHoodAndBootCentre.x, carHoodAndBootLength.x, carHoodAndBootHeight.x - margin, floor, width);
        SetBox(boxes[1], (hoodStart + bootEnd) * 0.5f, hoodStart - bootEnd, cabinHeight - margin, floor, width);
        SetBox(boxes[2], carHoodAndBootCentre.y, carHoodAndBootLength.y, carHoodAndBootHeight.y - margin, floor, width);
    }

    private void SetBox(BoxCollider box, float alongCentre, float length, float height, float floor, float width)
    {
        box.center = new Vector3(carCentre.x, floor + height * 0.5f, carCentre.z + alongCentre);
        box.size = new Vector3(width, height, length);
    }

    private static GameObject CreatePiece(Transform parent, Mesh mesh, Material material)
    {
        var go = new GameObject("Piece", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        return go;
    }

    private static Mesh BorrowPrimitiveMesh(PrimitiveType type)
    {
        var primitive = GameObject.CreatePrimitive(type);
        Mesh mesh = primitive.GetComponent<MeshFilter>().sharedMesh;
        Destroy(primitive);
        return mesh;
    }

    private void OnValidate()
    {
        segmentLength = Mathf.Max(1f, segmentLength);
        buildingHeight.y = Mathf.Max(buildingHeight.x, buildingHeight.y);
        buildingDepth.y = Mathf.Max(buildingDepth.x, buildingDepth.y);
        poolSize = Vector2.Max(poolSize, Vector2.zero);
        backlightSize = Vector2.Max(backlightSize, Vector2.zero);
    }
}
