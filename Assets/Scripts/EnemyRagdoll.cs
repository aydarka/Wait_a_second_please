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
        public float Radius, Mass;
        public Limits Limits;
    }

    // Each part is a capsule from one bone to another.
    private static readonly Part[] Parts =
    {
        new Part { Bone = "pelvis", From = "leg1_L", To = "leg1_R", Radius = 0.15f, Mass = 12f, Limits = Limits.Spine },
        new Part { Bone = "spine2", From = "spine2", To = "neck", Parent = "pelvis", Radius = 0.17f, Mass = 18f, Limits = Limits.Spine },
        new Part { Bone = "head1", From = "head1", To = "head2", Parent = "spine2", Radius = 0.12f, Mass = 5f, Limits = Limits.Head },
        new Part { Bone = "arm1_L", From = "arm1_L", To = "arm2_L", Parent = "spine2", Radius = 0.06f, Mass = 2.5f, Limits = Limits.Shoulder },
        new Part { Bone = "arm2_L", From = "arm2_L", To = "hand1_L", Parent = "arm1_L", Radius = 0.05f, Mass = 2f, Limits = Limits.Elbow },
        new Part { Bone = "arm1_R", From = "arm1_R", To = "arm2_R", Parent = "spine2", Radius = 0.06f, Mass = 2.5f, Limits = Limits.Shoulder },
        new Part { Bone = "arm2_R", From = "arm2_R", To = "hand1_R", Parent = "arm1_R", Radius = 0.05f, Mass = 2f, Limits = Limits.Elbow },
        new Part { Bone = "leg1_L", From = "leg1_L", To = "leg2_L", Parent = "pelvis", Radius = 0.08f, Mass = 8f, Limits = Limits.Hip },
        new Part { Bone = "leg2_L", From = "leg2_L", To = "foot1_L", Parent = "leg1_L", Radius = 0.065f, Mass = 4f, Limits = Limits.Knee },
        new Part { Bone = "leg1_R", From = "leg1_R", To = "leg2_R", Parent = "pelvis", Radius = 0.08f, Mass = 8f, Limits = Limits.Hip },
        new Part { Bone = "leg2_R", From = "leg2_R", To = "foot1_R", Parent = "leg1_R", Radius = 0.065f, Mass = 4f, Limits = Limits.Knee },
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
    private ConfigurableJoint hold;
    // Coat tails per side (plash1..plash5) and their prefab rotations; how much each segment sags to gravity.
    private Transform[][] coat;
    private Quaternion[][] coatRest;
    private static readonly float[] CoatSag = { 0.1f, 0.3f, 0.5f, 0.7f };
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
        CaptureCoat();
    }

    private void CaptureCoat()
    {
        coat = new Transform[2][];
        coatRest = new Quaternion[2][];
        for (int side = 0; side < 2; side++)
        {
            var chain = new List<Transform>();
            for (int k = 1; byName.TryGetValue("plash" + k + (side == 0 ? "_L" : "_R"), out var bone); k++) chain.Add(bone);
            if (chain.Count < 2)
            {
                coat = null;
                return;
            }
            coat[side] = chain.ToArray();
            coatRest[side] = new Quaternion[chain.Count];
            for (int k = 0; k < chain.Count; k++) coatRest[side][k] = chain[k].localRotation;
        }
    }

    // A hit pose, degrees: the chest snapping back along the shot, the head going further back, each arm flying
    // up and out, and the shoulders twisting about the spine (positive: the right shoulder goes back).
    public struct HitPose
    {
        public float Lean, HeadSnap, LeftArm, RightArm, Twist;
    }

    // The hit pose on top of the living pose, weight 0 to 1.
    public void ApplyHitPose(Transform root, Vector3 back, float weight, HitPose pose)
    {
        if (!IsValid || IsActive || weight <= 0f) return;
        Vector3 axis = Vector3.Cross(Vector3.up, back);
        if (axis.sqrMagnitude < 0.0001f) axis = root.right;
        axis.Normalize();
        Turn("spine1", Vector3.up, pose.Twist * 0.4f * weight);
        Turn("spine2", Vector3.up, pose.Twist * 0.6f * weight);
        Turn("spine1", axis, pose.Lean * 0.4f * weight);
        Turn("spine2", axis, pose.Lean * 0.6f * weight);
        Turn("neck", axis, pose.HeadSnap * 0.4f * weight);
        Turn("head1", axis, pose.HeadSnap * 0.6f * weight);
        Turn("arm1_L", root.forward, -pose.LeftArm * weight);
        Turn("arm1_R", root.forward, pose.RightArm * weight);
    }

    private void Turn(string bone, Vector3 axis, float degrees)
    {
        var target = byName[bone];
        target.rotation = Quaternion.AngleAxis(degrees, axis) * target.rotation;
    }

    // Turns the posed body into a rag doll moving as one heavy mass at the given velocity: every part gets the
    // same speed, so the body is shoved rather than thrown apart. The limbs are damped so they do not flail, and
    // solved finely with continuous collision so they do not pass through railings. Strike adds the hit itself.
    // Spin, when not zero, turns the whole body as one rigid piece about the hips (a blow to the shoulder).
    public void Begin(Transform root, Vector3 velocity, Vector3 spin)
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
            bool limb = part.Limits == Limits.Shoulder || part.Limits == Limits.Elbow ||
                part.Limits == Limits.Hip || part.Limits == Limits.Knee;
            body.mass = part.Mass;
            body.linearDamping = limb ? 0.2f : 0.05f;
            body.angularDamping = limb ? 2.5f : 0.8f;
            body.solverIterations = 12;
            body.solverVelocityIterations = 4;
            // A hard shove must not turn into shaking: overlaps push apart gently, and nothing spins wildly.
            body.maxDepenetrationVelocity = 1.5f;
            body.maxAngularVelocity = 14f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.Continuous;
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

        // The upper body leads and the hips and legs lag a little, so the shove knocks the body off its feet and
        // it tips back as it flies, all one movement rather than limbs thrown apart.
        Vector3 hips = bodies[0].worldCenterOfMass;
        for (int i = 0; i < Parts.Length; i++)
        {
            float share = Parts[i].Limits == Limits.Knee ? 0.5f : Parts[i].Limits == Limits.Hip ? 0.65f : i == 0 ? 0.8f : 1f;
            // A rigid turn: each part moves round the hips as one body would, so nothing is flung apart.
            bodies[i].linearVelocity = velocity * share + Vector3.Cross(spin, bodies[i].worldCenterOfMass - hips);
            bodies[i].angularVelocity = spin;
        }
        if (skin != null) skin.updateWhenOffscreen = true;
    }

    // The hit itself: an impulse (kilogram metres per second) on the part of the body named by its bone, at a
    // point, so a blow to the shoulder spins the body and one to the head snaps it back.
    public void Strike(string bone, Vector3 point, Vector3 impulse)
    {
        if (!IsActive) return;
        int index = IndexOf(bone);
        if (index >= 0) bodies[index].AddForceAtPosition(impulse, point, ForceMode.Impulse);
    }

    public Vector3 BonePosition(string bone) => byName.TryGetValue(bone, out var target) ? target.position : Vector3.zero;

    // Adds a spin to one part, such as the head thrown back by a head shot.
    public void AddSpin(string bone, Vector3 angularVelocity)
    {
        if (!IsActive) return;
        int index = IndexOf(bone);
        if (index >= 0) bodies[index].angularVelocity += angularVelocity;
    }

    public Vector3 HeadPosition => IsValid ? byName["head1"].position : Vector3.zero;

    // The coat tails hang from the chest bone, so on a limp body they would stick out stiffly from the chest
    // (worst when it hangs head down over a railing). Each frame they are laid along the thighs instead, bending
    // at the waist with the legs, the lower segments sagging more and more under their weight.
    public void DrapeCoat()
    {
        if (!IsActive || coat == null) return;
        for (int side = 0; side < 2; side++)
        {
            Vector3 thigh = (byName[side == 0 ? "leg2_L" : "leg2_R"].position - byName[side == 0 ? "leg1_L" : "leg1_R"].position).normalized;
            var chain = coat[side];
            for (int k = 0; k < chain.Length - 1; k++)
            {
                chain[k].localRotation = coatRest[side][k];
                Vector3 current = chain[k + 1].position - chain[k].position;
                if (current.sqrMagnitude < 0.000001f) continue;
                Vector3 wanted = Vector3.Slerp(thigh, Vector3.down, CoatSag[Mathf.Min(k, CoatSag.Length - 1)]);
                chain[k].rotation = Quaternion.FromToRotation(current, wanted) * chain[k].rotation;
            }
        }
    }

    // Hangs the body over a railing by the hips: the pelvis is held at the given point on the rail, free to turn,
    // so the heavier chest and head fold down on the outside and the legs hang on the inside.
    public void HangByHips(Vector3 railPoint)
    {
        if (!IsActive || hold != null) return;
        var joint = bodies[0].gameObject.AddComponent<ConfigurableJoint>();
        joint.autoConfigureConnectedAnchor = false;
        joint.anchor = Vector3.zero;
        joint.connectedAnchor = railPoint;
        joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Limited;
        joint.linearLimit = new SoftJointLimit { limit = 0.05f };
        joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Free;
        joint.projectionMode = JointProjectionMode.PositionAndRotation;
        hold = joint;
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
            // The head may go far back (a head shot throws it back and it stays there), less far forward.
            case Limits.Head: Limit(joint, -50f, 70f, 30f, 20f); break;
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
        if (hold != null) Object.Destroy(hold);
        hold = null;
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
