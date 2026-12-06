// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace FineTune;

/// <summary>
/// Tiny constructor-injection helper of the composition root. The popup, Jam Room and other screens are developed
/// in parallel and their constructors grow new service parameters (scenes, jam room, recorder, sleep timer,
/// spectrum …); building them through this resolver keeps <c>App.xaml.cs</c> independent of those signatures.
/// <para>Rules: the public constructor with the most parameters that can all be satisfied wins. A parameter is
/// satisfied by a registered instance assignable to its type, by recursively constructing a concrete
/// <c>FineTune.*</c> class (depth ≤ 3, the result is registered for reuse when <see cref="Register{T}"/> semantics
/// apply), or by its default value / <c>null</c> when optional or nullable.</para>
/// UI-thread only.
/// </summary>
public sealed class ServiceResolver
{
    private const int MaxDepth = 3;
    private readonly List<object> _instances = new();

    /// <summary>Registers <paramref name="instance"/> for every type it is assignable to. Null is ignored.</summary>
    public ServiceResolver Register<T>(T? instance) where T : class
    {
        if (instance is not null && !_instances.Contains(instance)) _instances.Insert(0, instance);
        return this;
    }

    /// <summary>Most recently registered instance assignable to <typeparamref name="T"/>.</summary>
    public T? Get<T>() where T : class => (T?)Find(typeof(T));

    /// <summary>Creates <typeparamref name="T"/> (and registers it). Throws when no constructor can be satisfied.</summary>
    public T Create<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class
    {
        object? created = TryCreate(typeof(T), 0, out string? error);
        if (created is null) throw new InvalidOperationException("Cannot construct " + typeof(T).FullName + ": " + error);
        Register(created);
        return (T)created;
    }

    /// <summary>Creates the type named <paramref name="fullTypeName"/> from this assembly, or returns null (with a reason).</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "FineTune.App is not trimmed (PublishTrimmed=false).")]
    [UnconditionalSuppressMessage("Trimming", "IL2057", Justification = "FineTune.App is not trimmed (PublishTrimmed=false).")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "FineTune.App is not trimmed (PublishTrimmed=false).")]
    public object? TryCreate(string fullTypeName, out string? error)
    {
        Type? type = typeof(ServiceResolver).Assembly.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
        if (type is null)
        {
            error = fullTypeName + " does not exist in this build.";
            return null;
        }
        object? created = TryCreate(type, 0, out error);
        if (created is not null) Register(created);
        return created;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "FineTune.App is not trimmed (PublishTrimmed=false).")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "FineTune.App is not trimmed (PublishTrimmed=false).")]
    private object? TryCreate(Type type, int depth, out string? error)
    {
        error = null;
        if (type.IsAbstract || type.IsInterface)
        {
            error = type.Name + " is not a concrete class.";
            return null;
        }

        ConstructorInfo[] ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .OrderByDescending(c => c.GetParameters().Length)
            .ToArray();
        if (ctors.Length == 0)
        {
            error = type.Name + " has no public constructor.";
            return null;
        }

        var failures = new List<string>();
        foreach (ConstructorInfo ctor in ctors)
        {
            ParameterInfo[] parameters = ctor.GetParameters();
            var args = new object?[parameters.Length];
            bool ok = true;
            for (int i = 0; i < parameters.Length && ok; i++)
            {
                ok = TryResolveParameter(parameters[i], depth, out args[i], out string? why);
                if (!ok) failures.Add(type.Name + "(" + parameters[i].ParameterType.Name + " " + parameters[i].Name + "): " + why);
            }
            if (!ok) continue;
            try
            {
                return ctor.Invoke(args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                failures.Add(type.Name + " constructor threw " + ex.InnerException.GetType().Name + ": " + ex.InnerException.Message);
            }
        }
        error = string.Join("; ", failures);
        return null;
    }

    private bool TryResolveParameter(ParameterInfo parameter, int depth, out object? value, out string? why)
    {
        why = null;
        Type type = parameter.ParameterType;
        value = Find(type);
        if (value is not null) return true;

        bool nullable = !type.IsValueType && new NullabilityInfoContext().Create(parameter).WriteState == NullabilityState.Nullable;
        if (parameter.HasDefaultValue)
        {
            value = parameter.DefaultValue;
            return true;
        }
        if (nullable)
        {
            value = null;
            return true;
        }
        if (depth < MaxDepth && type.IsClass && !type.IsAbstract && type.Namespace?.StartsWith("FineTune", StringComparison.Ordinal) == true)
        {
            value = TryCreate(type, depth + 1, out why);
            if (value is not null)
            {
                Register(value);
                return true;
            }
        }
        why ??= "no registered " + type.Name;
        return false;
    }

    private object? Find(Type type)
    {
        foreach (object instance in _instances)
        {
            if (type.IsInstanceOfType(instance)) return instance;
        }
        return null;
    }
}
