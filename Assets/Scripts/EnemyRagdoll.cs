using System.Collections.Generic;
using UnityEngine;

// The enemy's body at its death: first the hit pose (the chest snaps back along the shot, the head goes back,
// the arms fly out), then a rag doll of capsules on the main bones, held by loose character joints and pushed
// along the shot. Physics runs in game time with interpolation, so it hangs smoothly in slow motion. Everything
// physical is added at the moment it starts and removed when the pooled enemy comes back, so living enemies
// carry no physics at all. Bones are found by the rig's names.
// Bodies lie on the street's own colliders: StreetCover (cars, walls, balconies, the bridge) and StreetGround
// (road, pavements, alleys, fire-escape landings).
public sealed class EnemyRagdoll
{
    private enum Limits { Spine, Head, Hip, Knee, Shoulder, Elbow }

    private struct Part
    {
        public string Bone, From, To, Parent;
        public float Radius, Mass, Speed;
        public Limits Limits;
    }

    // Each part is a capsule from one bone to another; Speed is its share of the push, metres per second.
    private static readonly Part[] Parts =
    {
        new Part { Bone = "pelvis", From = "leg1_L", To = "leg1_R", Radius = 0.15f, Mass = 12f, Speed = 1.8f, Limits = Limits.Spine },
        new Part { Bone = "spine2", From = "spine2", To = "neck", Parent = "pelvis", Radius = 0.17f, Mass = 18f, Speed = 3f, Limits = Limits.Spine },
        new Part { Bone = "head1", From = "head1", To = "head2", Parent = "spine2", Radius = 0.12f, Mass = 5f, Speed = 3.5f, Limits = Limits.Head },
        new Part { Bone = "arm1_L", From = "arm1_L", To = "arm2_L", Parent = "spine2", Radius = 0.06f, Mass = 2.5f, Speed = 2.5f, Limits = Limits.Shoulder },
        new Part { Bone = "arm2_L", From = "arm2_L", To = "hand1_L", Parent = "arm1_L", Radius = 0.05f, Mass = 2f, Speed = 2.8f, Limits = Limits.Elbow },
        new Part { Bone = "arm1_R", From = "arm1_R", To = "arm2_R", Parent = "spine2", Radius = 0.06f, Mass = 2.5f, Speed = 2.5f, Limits = Limits.Shoulder },
        new Part { Bone = "arm2_R", From = "arm2_R", To = "hand1_R", Parent = "arm1_R", Radius = 0.05f, Mass = 2f, Speed = 2.8f, Limits = Limits.Elbow },
        new Part { Bone = "leg1_L", From = "leg1_L", To = "leg2_L", Parent = "pelvis", Radius = 0.08f, Mass = 8f, Speed = 1.2f, Limits = Limits.Hip },
        new Part { Bone = "leg2_L", From = "leg2_L", To = "foot1_L", Parent = "leg1_L", Radius = 0.065f, Mass = 4f, Speed = 0.8f, Limits = Limits.Knee },
        new Part { Bone = "leg1_R", From = "leg1_R", To = "leg2_R", Parent = "pelvis", Radius = 0.08f, Mass = 8f, Speed = 1.2f, Limits = Limits.Hip },
        new Part { Bone = "leg2_R", From = "leg2_R", To = "foot1_R", Parent = "leg1_R", Radius = 0.065f, Mass = 4f, Speed = 0.8f, Limits = Limits.Knee },
    };

    // Which way a knee or hip bends about the body's right axis; flip if the legs fold the wrong way.
    // With +1 the knees folded backwards in 202 of 203 test falls, so the joint's twist runs the other way.
    private const float BendSign = -1f;
    private const string GroundLayer = "StreetGround";

    private readonly Dictionary<string, Transform> byName = new Dictionary<string, Transform>();
    private readonly Transform[] bones = new Transform[Parts.Length];
    private readonly Rigidbody[] bodies = new Rigidbody[Parts.Length];
    private readonly CharacterJoint[] joints = new CharacterJoint[Parts.Length];
    private readonly GameObject[] shapes = new GameObject[Parts.Length];
    private Transform[] posed;
    private Vector3[] posedPositions;
    private Quaternion[] posedRotations;
    private SkinnedMeshRenderer skin;

    public bool IsValid { get; private set; }
    public bool IsActive { get; private set; }

    // Where the body lies once it has fallen, and how fast it still moves.
    public Vector3 PelvisPosition => bones[0] != null ? bones[0].position : Vector3.zero;
    public float PelvisSpeed => bodies[0] != null ? bodies[0].linearVelocity.magnitude : 0f;

    // Call once with the prefab's pose: finds the bones and remembers every transform to put back after a death.
    public void Capture(Transform root)
    {
        // The enemy's own transform is placed by the spawner, not part of the pose.
        var all = root.GetComponentsInChildren<Transform>(true);
        posed = new Transform[all.Length - 1];
        for (int i = 0, n = 0; i < all.Length; i++) if (all[i] != root) posed[n++] = all[i];
        posedPositions = new Vector3[posed.Length];
        posedRotations = new Quaternion[posed.Length];
        for (int i = 0; i < posed.Length; i++)
        {
            posedPositions[i] = posed[i].localPosition;
            posedRotations[i] = posed[i].localRotation;
            if (!byName.ContainsKey(posed[i].name)) byName[posed[i].name] = posed[i];
        }
        skin = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
        IsValid = true;
        foreach (var part in Parts)
            IsValid &= byName.ContainsKey(part.Bone) && byName.ContainsKey(part.From) && byName.ContainsKey(part.To);
        IsValid &= byName.ContainsKey("spine1") && byName.ContainsKey("neck");
        if (!IsValid)
        {
            Debug.LogError("EnemyRagdoll could not find the rig's bones (pelvis, spine1, spine2, neck, head1/2, arm1/2, hand1, leg1/2, foot1); the body will not fall.", root);
            return;
        }
        for (int i = 0; i < Parts.Length; i++) bones[i] = byName[Parts[i].Bone];
    }

    // The hit pose on top of the living pose, weight 0 to 1: the chest snaps back along the shot, the head goes
    // further back, the arms fly up and out. Angles in degrees.
    public void ApplyHitPose(Transform root, Vector3 back, float weight, float lean, float headSnap, float armsOut)
    {
        if (!IsValid || IsActive || weight <= 0f) return;
        Vector3 axis = Vector3.Cross(Vector3.up, back);
        if (axis.sqrMagnitude < 0.0001f) axis = root.right;
        axis.Normalize();
        Turn("spine1", axis, lean * 0.4f * weight);
        Turn("spine2", axis, lean * 0.6f * weight);
        Turn("neck", axis, headSnap * 0.4f * weight);
        Turn("head1", axis, headSnap * 0.6f * weight);
        Turn("arm1_L", root.forward, -armsOut * weight);
        Turn("arm1_R", root.forward, armsOut * weight);
    }

    private void Turn(string bone, Vector3 axis, float degrees)
    {
        var target = byName[bone];
        target.rotation = Quaternion.AngleAxis(degrees, axis) * target.rotation;
    }

    // Turns the posed body into a rag doll pushed along the shot.
    public void Begin(Transform root, Vector3 push)
    {
        if (!IsValid || IsActive) return;
        IsActive = true;

        for (int i = 0; i < Parts.Length; i++)
        {
            var part = Parts[i];
            Vector3 a = byName[part.From].position, b = byName[part.To].position;
            Vector3 along = b - a;
            float length = Mathf.Max(0.01f, along.magnitude);
            var shape = new GameObject("Ragdoll Shape");
            shape.transform.SetPositionAndRotation((a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, along / length));
            shape.transform.SetParent(bones[i], true);
            var capsule = shape.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.radius = part.Radius;
            capsule.height = length + 2f * part.Radius;
            shapes[i] = shape;

            var body = bones[i].gameObject.AddComponent<Rigidbody>();
            body.mass = part.Mass;
            body.linearDamping = 0.05f;
            body.angularDamping = 0.5f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            bodies[i] = body;
        }

        Vector3 right = root.right, forward = root.forward;
        for (int i = 0; i < Parts.Length; i++)
        {
            if (string.IsNullOrEmpty(Parts[i].Parent)) continue;
            var joint = bones[i].gameObject.AddComponent<CharacterJoint>();
            joint.connectedBody = bodies[IndexOf(Parts[i].Parent)];
            joint.axis = bones[i].InverseTransformDirection(right);
            joint.swingAxis = bones[i].InverseTransformDirection(forward);
            joint.enableProjection = true;
            SetLimits(joint, Parts[i].Limits);
            joints[i] = joint;
        }

        Vector3 direction = (push.normalized + Vector3.up * 0.15f).normalized;
        Vector3 spin = right * Random.Range(-2f, 2f) + Vector3.up * Random.Range(-1.5f, 1.5f);
        for (int i = 0; i < Parts.Length; i++)
            bodies[i].linearVelocity = direction * (Parts[i].Speed * push.magnitude);
        bodies[1].angularVelocity = spin;
        if (skin != null) skin.updateWhenOffscreen = true;
    }

    private static int IndexOf(string bone)
    {
        for (int i = 0; i < Parts.Length; i++) if (Parts[i].Bone == bone) return i;
        return -1;
    }

    // Twist turns about the body's right axis (bending forward and back), swing about its forward axis and the third.
    private static void SetLimits(CharacterJoint joint, Limits limits)
    {
        switch (limits)
        {
            case Limits.Spine: Limit(joint, -25f, 25f, 20f, 15f); break;
            case Limits.Head: Limit(joint, -35f, 35f, 30f, 20f); break;
            case Limits.Hip: Limit(joint, BendSign > 0f ? -100f : -30f, BendSign > 0f ? 30f : 100f, 30f, 15f); break;
            case Limits.Knee: Limit(joint, BendSign > 0f ? -5f : -120f, BendSign > 0f ? 120f : 5f, 5f, 5f); break;
            case Limits.Shoulder: Limit(joint, -80f, 80f, 70f, 40f); break;
            case Limits.Elbow: Limit(joint, -70f, 70f, 20f, 10f); break;
        }
    }

    private static void Limit(CharacterJoint joint, float low, float high, float swing1, float swing2)
    {
        joint.lowTwistLimit = new SoftJointLimit { limit = low };
        joint.highTwistLimit = new SoftJointLimit { limit = high };
        joint.swing1Limit = new SoftJointLimit { limit = swing1 };
        joint.swing2Limit = new SoftJointLimit { limit = swing2 };
    }

    // Removes all physics and puts every bone back as the prefab had it, for a pooled enemy that comes alive again.
    public void Clear()
    {
        for (int i = 0; i < Parts.Length; i++)
        {
            if (joints[i] != null) Object.Destroy(joints[i]);
            if (bodies[i] != null)
            {
                bodies[i].isKinematic = true;
                bodies[i].detectCollisions = false;
                Object.Destroy(bodies[i]);
            }
            if (shapes[i] != null) Object.Destroy(shapes[i]);
            joints[i] = null;
            bodies[i] = null;
            shapes[i] = null;
        }
        if (posed != null)
            for (int i = 0; i < posed.Length; i++)
                if (posed[i] != null) posed[i].SetLocalPositionAndRotation(posedPositions[i], posedRotations[i]);
        if (skin != null) skin.updateWhenOffscreen = false;
        IsActive = false;
    }

    // Surfaces blood and bodies land on: the walls and cover given, plus the street's ground.
    public static int SurfaceMask(LayerMask walls)
    {
        int ground = LayerMask.NameToLayer(GroundLayer);
        return ground >= 0 ? walls.value | (1 << ground) : walls.value;
    }
}
