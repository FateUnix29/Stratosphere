using System.Collections.Concurrent;
using System.Reflection;

namespace Stratosphere.Core.ECS.Systems;

internal static class SystemInjector
{
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> Fields = new();
    public static void Inject(EntitySystem system, Func<Type, (object? Value, string? Problem)> resolve)
    {
        foreach (var field in FieldsOf(system.GetType()))
        {
            var (value, problem) = resolve(field.FieldType);
            if (value == null)
                throw new InvalidOperationException($"{system.GetType().Name}.{field.Name} asks for {field.FieldType.Name} using the [Dependency] attribute, but {problem}");

            field.SetValue(system, value);
        }
    }

    private static FieldInfo[] FieldsOf(Type type) => Fields.GetOrAdd(type, static t =>
    {
        var found = new List<FieldInfo>();
        for (var at = t; at != null && at != typeof(EntitySystem) && at != typeof(object); at = at.BaseType)
        {
            foreach (var field in at.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (field.GetCustomAttribute<DependencyAttribute>() == null) continue;
                if (field.IsStatic) throw new InvalidOperationException($"{at.Name}.{field.Name} is a static field, yet has a [Dependency] attribute. Only instance fields can be injected, as each world has its own systems.");
                found.Add(field);
            }
        }
        return found.ToArray();
    });
}
