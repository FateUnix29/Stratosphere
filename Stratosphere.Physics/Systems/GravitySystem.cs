using System.Numerics;
using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Components;
using Stratosphere.Core.ECS.Events;
using Stratosphere.Core.ECS.Systems;
using Stratosphere.Core.Maths;
using Stratosphere.Core.Spatial;
using Stratosphere.Physics.Components;

namespace Stratosphere.Physics.Systems;

[RegisterSystem]
public sealed partial class GravitySystem : EntitySystem
{
    [Dependency] private readonly TransformSystem _transforms = default!;
    [Dependency] private readonly PhysicsSystem _physics = default!;

    private readonly SpacialIndex<EntityUid> _volumes = new();
    private readonly List<EntityUid> _candidates = new();
    private Dictionary<EntityUid, Vector3> _applied = new();
    private Dictionary<EntityUid, Vector3> _appliedNext = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<GravityVolumeComponent, ComponentShutdown>(OnShutdown);
        _physics.BeforeStep += OnBeforeStep;
    }

    private void OnShutdown(Entity<GravityVolumeComponent> ent, ref ComponentShutdown args) => _volumes.Remove(ent);

    public Vector3 GetGravity(EntityUid uid) { RefreshVolumes(); return Sample(uid); }
    private void OnBeforeStep(float step)
    {
        RefreshVolumes();
        (_applied, _appliedNext) = (_appliedNext, _applied);
        _appliedNext.Clear();

        foreach (var (uid,body) in Query<PhysicsBodyComponent>().With<TransformComponent>())
        {
            if (body.Kind != BodyKind.Dynamic) continue;
            var mass = _physics.GetMass(uid);
            if (mass <= 0f) continue;
            var gravity = Sample(uid);
            _appliedNext[uid] = gravity;
            _applied.TryGetValue(uid, out var before);
            if (gravity == Vector3.Zero && before == Vector3.Zero) continue;
            _physics.ApplyForce(uid, gravity*mass, wake:gravity!=before);
        }
    }

    private void RefreshVolumes()
    {
        foreach (var (uid,volume) in Query<GravityVolumeComponent>().With<TransformComponent>())
        {
            if (!volume.Enabled) { _volumes.Remove(uid); continue; }
            var (position,rotation) = _transforms.GetExactPose(uid);
            var center = position + Vector3d.Rotate(rotation, ToD(volume.Center));
            var reach = volume.Shape == GravityShape.Sphere ? new Vector3d(volume.Radius, volume.Radius, volume.Radius) : AxisAlignedReach(rotation, volume.HalfExtents);
            _volumes.Set(uid, new WorldBox(center, reach));
        }
    }

    private Vector3 Sample(EntityUid uid)
    {
        var (where,_) = _transforms.GetExactPose(uid); /* THE WHERE!?!?!?! */
        _candidates.Clear();
        _volumes.QueryPoint(where,_candidates);
        if (_candidates.Count==0) return Vector3.Zero; /* The more I write, the less spaces I'm adding... */

        var best= int.MinValue; /* see */
        var total = Vector3.Zero;
        foreach (var vid in _candidates)
        {
            if (!Exists(vid)||!TryComp<GravityVolumeComponent>(vid, out var volume)||!volume.Enabled) continue;
            if (volume.Priority < best) continue;

            var (relative,_) = _transforms.GetRelativePose(vid,uid);
            if (!Inside(volume, relative, out var offset)) continue;
            Vector3 pull;
            if (volume.Mode == GravityMode.Directional)
            {
                if (volume.Direction == Vector3.Zero) continue;
                pull = Vector3.Normalize(volume.Direction) * volume.Strength;
            }
            else
            {
                var distance = offset.Magnitude;
                if (distance < 1e-9) continue; /* hm. uh. nowhere. is down. */
                var strength = Strength(volume, distance);
                var toward = offset * (-strength / distance);
                pull = new Vector3((float) toward.X, (float) toward.Y, (float) toward.Z);
            }

            var (_, rotation) = _transforms.GetExactPose(vid);
            pull = Vector3.Transform(pull,rotation);
            if (volume.Priority>best) { best = volume.Priority; total = pull; }
            else total += pull;
        }

        return total;
    }

    private static double Strength(GravityVolumeComponent volume, double distance)
    {
        if (volume.Falloff == 0f) return volume.Strength;
        var reference = Math.Max(volume.FalloffReference, 1e-6f);
        var effective = Math.Max(distance, Math.Max(volume.FalloffMinDistance, 1e-6f));
        var strength = volume.Strength * Math.Pow(effective / reference, -volume.Falloff);
        return double.IsFinite(strength) ? Math.Clamp(strength, -float.MaxValue, float.MaxValue) : 0.0;
    }

    private static bool Inside(GravityVolumeComponent volume, Vector3d relative, out Vector3d offset)
    {
        offset = relative-ToD(volume.Center);
        return volume.Shape == GravityShape.Sphere
            ? offset.Magnitude <= volume.Radius
            : Math.Abs(offset.X) <= volume.HalfExtents.X && Math.Abs(offset.Y) <= volume.HalfExtents.Y && Math.Abs(offset.Z) <= volume.HalfExtents.Z;
            /* can cubes quit being such fuckasses and let us measure them easier. like. why cant you just be a sphere. fuck you. */
    }

    private static Vector3d AxisAlignedReach(Quaternion rotation, Vector3 half)
    {
        var x = Vector3d.Rotate(rotation, new Vector3d(half.X, 0, 0));
        var y = Vector3d.Rotate(rotation, new Vector3d(0, half.Y, 0));
        var z = Vector3d.Rotate(rotation, new Vector3d(0, 0, half.Z));
        return new Vector3d(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y), Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
    }

    private static Vector3d ToD(Vector3 v) => new(v.X, v.Y, v.Z);
}
