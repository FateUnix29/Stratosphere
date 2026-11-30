using System.Numerics;
using Stratosphere.Box3D;
using Stratosphere.Core.Maths;

namespace Stratosphere.Physics;

/// <summary>
/// A small helper to convert to and from Stratosphere and Box3D types.
/// </summary>
public static class PhysicsConversions
{
    public static b3Pos ToBox3D(this Vector3d v) => new() { x = v.X, y = v.Y, z = v.Z };
    public static b3Vec3 ToBox3D(this Vector3 v) => new() { x = v.X, y = v.Y, z = v.Z };
    public static b3Quat ToBox3D(this Quaternion q) => new() { v = new b3Vec3 { x = q.X, y = q.Y, z = q.Z }, s = q.W };

    public static Vector3d ToVector3d(this b3Pos p) => new(p.x, p.y, p.z);
    public static Vector3 ToVector3(this b3Vec3 v) => new(v.x, v.y, v.z);
    public static Quaternion ToQuaternion(this b3Quat q) => new(q.v.x, q.v.y, q.v.z, q.s);
}
