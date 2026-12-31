using System.Reflection;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;

namespace Framework.Tests.Diagnostics;

// Compile this diagnostic separately from the common behavior suite. The sibling
// type used by another caller cohort must not satisfy the nested signature.
public sealed class HttpHistogramHistoricalContractTests
{
    [Fact]
    public void Historical_nested_type_and_all_seven_instance_members_are_bindable()
    {
        var http = typeof(OpenTelemetryOptions.HttpOptions);
        Assert.Equal("GhaylStack.Framework.Web", http.Assembly.GetName().Name);
        Assert.Equal("GhaylStack.Framework.Web.Observability.OpenTelemetry.OpenTelemetryOptions+HttpOptions",
            http.FullName);
        var nested = http.GetNestedType("HistogramOptions", BindingFlags.Public);
        Assert.NotNull(nested);
        Assert.Equal(http, nested.DeclaringType);
        Assert.True(nested.IsNestedPublic);
        Assert.True(nested.IsClass);
        Assert.True(nested.IsSealed);
        var constructor = nested.GetConstructor(Type.EmptyTypes);
        Assert.NotNull(constructor);

        var histograms = Property(http, "Histograms", nested, NullabilityState.NotNull);
        var enabled = Property(nested, "Enabled", typeof(bool), NullabilityState.NotNull);
        var boundaries = Property(nested, "BucketBoundaries", typeof(double[]), NullabilityState.Nullable);
        var left = new OpenTelemetryOptions.HttpOptions();
        var right = new OpenTelemetryOptions.HttpOptions();
        var original = histograms.GetValue(left);
        var peer = histograms.GetValue(right);
        Assert.NotNull(original);
        Assert.NotNull(peer);
        Assert.NotSame(original, peer);
        Assert.True(Assert.IsType<bool>(enabled.GetValue(original)));
        Assert.Null(boundaries.GetValue(original));

        var replacement = constructor.Invoke([]);
        Assert.True(Assert.IsType<bool>(enabled.GetValue(replacement)));
        Assert.Null(boundaries.GetValue(replacement));
        histograms.SetValue(left, replacement);
        Assert.Same(replacement, histograms.GetValue(left));
        enabled.SetValue(replacement, false);
        double[] seconds = [0.02, 0.4, 1];
        boundaries.SetValue(replacement, seconds);
        Assert.Same(seconds, boundaries.GetValue(histograms.GetValue(left)));
        seconds[1] = 0.75;
        Assert.Equal(0.75, Assert.IsType<double[]>(boundaries.GetValue(replacement))[1]);
        Assert.False(Assert.IsType<bool>(enabled.GetValue(replacement)));
        Assert.Same(peer, histograms.GetValue(right));
        Assert.True(Assert.IsType<bool>(enabled.GetValue(peer)));
        Assert.Null(boundaries.GetValue(peer));
        boundaries.SetValue(replacement, null);
        Assert.Null(boundaries.GetValue(replacement));
    }

    private static PropertyInfo Property(Type owner, string name, Type expected, NullabilityState state)
    {
        var property = owner.GetProperty(name, BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(property);
        Assert.Equal(expected, property.PropertyType);
        Assert.Empty(property.GetIndexParameters());
        var annotation = new NullabilityInfoContext().Create(property);
        Assert.Equal(state, annotation.ReadState);
        Assert.Equal(state, annotation.WriteState);

        var getter = property.GetGetMethod();
        var setter = property.GetSetMethod();
        Assert.NotNull(getter);
        Assert.NotNull(setter);
        Assert.Equal("get_" + name, getter.Name);
        Assert.Equal(expected, getter.ReturnType);
        Assert.Empty(getter.GetParameters());
        Assert.Empty(getter.ReturnParameter.GetRequiredCustomModifiers());
        Assert.Equal("set_" + name, setter.Name);
        Assert.Equal(typeof(void), setter.ReturnType);
        Assert.Empty(setter.ReturnParameter.GetRequiredCustomModifiers());
        var value = Assert.Single(setter.GetParameters());
        Assert.Equal("value", value.Name);
        Assert.Equal(expected, value.ParameterType);
        Assert.False(value.IsOptional);
        return property;
    }
}
