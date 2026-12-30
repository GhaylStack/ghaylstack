using System.Reflection;
using System.Runtime.CompilerServices;
using GhaylStack.Framework.Core.Exceptions;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class LocalizedErrorMetadataTests
{
    [Theory]
    [InlineData(typeof(LocalizedKeyNotFoundException), typeof(KeyNotFoundException))]
    [InlineData(typeof(LocalizedUnauthorizedAccessException), typeof(UnauthorizedAccessException))]
    public void Localization_fields_are_optional_only_where_the_public_view_allows_it(Type error, Type family)
    {
        var annotations = new NullabilityInfoContext();
        Assert.Equal(family, error.BaseType);
        Assert.NotNull(error.GetConstructor(Type.EmptyTypes));
        CheckInputs([typeof(string)], ["message"]);
        CheckInputs([typeof(string), typeof(Exception)], ["message", "innerException"]);

        CheckProperty("MessageKey", typeof(string), NullabilityState.Nullable);
        CheckProperty("ResourceSource", typeof(Type), NullabilityState.Nullable);
        CheckProperty("MessageArgs", typeof(IReadOnlyList<object>), NullabilityState.NotNull);

        void CheckInputs(Type[] types, string[] names)
        {
            var constructor = error.GetConstructor(types);
            Assert.NotNull(constructor);
            var parameters = constructor.GetParameters();
            Assert.Equal(names, parameters.Select(parameter => parameter.Name));
            foreach (var parameter in parameters)
            {
                Assert.False(parameter.IsOptional);
                Assert.Equal(NullabilityState.NotNull, annotations.Create(parameter).ReadState);
            }
        }

        void CheckProperty(string name, Type expected, NullabilityState state)
        {
            var view = typeof(ILocalizableMessage).GetProperty(name);
            Assert.NotNull(view);
            Assert.False(view.CanWrite);
            Assert.Equal(expected, view.PropertyType);
            Assert.Equal(state, annotations.Create(view).ReadState);

            var property = error.GetProperty(name);
            Assert.NotNull(property);
            Assert.Equal(expected, property.PropertyType);
            var setter = property.GetSetMethod();
            Assert.NotNull(setter);
            Assert.Contains(typeof(IsExternalInit), setter.ReturnParameter.GetRequiredCustomModifiers());
            var concrete = annotations.Create(property);
            Assert.Equal(state, concrete.ReadState);
            Assert.Equal(state, concrete.WriteState);
            if (expected.IsGenericType)
            {
                Assert.Equal(NullabilityState.NotNull, Assert.Single(concrete.GenericTypeArguments).ReadState);
                Assert.Equal(NullabilityState.NotNull, Assert.Single(annotations.Create(view).GenericTypeArguments).ReadState);
            }
        }
    }

    [Fact]
    public void Default_error_codes_and_fallback_text_match_the_running_framework()
    {
        Compare(new KeyNotFoundException(), new LocalizedKeyNotFoundException());
        Compare(new UnauthorizedAccessException(), new LocalizedUnauthorizedAccessException());

        static void Compare(Exception expected, Exception actual)
        {
            Assert.Equal(expected.HResult, actual.HResult);
            Assert.Equal(expected.Message, actual.Message);
            Assert.Null(actual.InnerException);
        }
    }

    [Fact]
    public void Only_the_error_consumer_may_format_the_translation_arguments()
    {
        const string key = "  Record.Status  ";
        const string display = "تعذّر عرض السجل";
        var value = new FormattingProbe();
        ILocalizableMessage[] failures =
        [
            new LocalizedKeyNotFoundException(message: display) { MessageKey = key, MessageArgs = [value, 71] },
            new LocalizedUnauthorizedAccessException(message: display) { MessageKey = key, MessageArgs = [value, 71] }
        ];
        foreach (var failure in failures)
        {
            Assert.Equal(display, Assert.IsAssignableFrom<Exception>(failure).Message);
            Assert.Equal(key, failure.MessageKey);
            Assert.Null(failure.ResourceSource);
            Assert.Collection(failure.MessageArgs,
                item => Assert.Same(value, item),
                item => Assert.Equal(71, Assert.IsType<int>(item)));
        }
        Assert.Equal(0, value.Count);
    }

    private sealed class FormattingProbe
    {
        internal int Count { get; private set; }

        public override string ToString()
        {
            Count++;
            return "formatted";
        }
    }
}
