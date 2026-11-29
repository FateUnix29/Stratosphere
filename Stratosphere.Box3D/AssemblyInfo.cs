using System.Runtime.CompilerServices;

/* Every type that crosses into Box3D is blittable, laid out to match the C ABI. Nothing for it to marshal. */

[assembly: DisableRuntimeMarshalling]
//[assembly: InternalsVisibleTo("Stratosphere.Box3D.Tests")] /* someday. */
