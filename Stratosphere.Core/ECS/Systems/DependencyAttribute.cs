namespace Stratosphere.Core.ECS.Systems;

[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class DependencyAttribute : Attribute { }
