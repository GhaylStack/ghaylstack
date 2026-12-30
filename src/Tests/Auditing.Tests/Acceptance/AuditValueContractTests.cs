using System;
using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Auditing.Contracts;
using Xunit;

namespace GhaylStack.Tests.Auditing.Acceptance;

public sealed class AuditValueContractTests
{
    private sealed class DerivedCancellationException : OperationCanceledException
    {
        public DerivedCancellationException() { }
        public DerivedCancellationException(string message) : base(message) { }
        public DerivedCancellationException(string message, Exception innerException) : base(message, innerException) { }
        public DerivedCancellationException(CancellationToken token) : base(token) { }
    }

    private enum ByteChoice : byte
    {
        First = 1,
        Second = 2
    }

    private enum SignedByteChoice : sbyte { None = 0 }
    private enum SignedShortChoice : short { None = 0 }
    private enum UnsignedShortChoice : ushort { None = 0 }
    private enum UnsignedIntChoice : uint { None = 0 }
    private enum SignedLongChoice : long { None = 0 }

    private enum WideChoice : ulong
    {
        LargestWritable = 9223372036854775807UL,
        FirstOverflow = 9223372036854775808UL,
        Maximum = ulong.MaxValue
    }

    [Fact]
    public void Public_entry_points_preserve_static_class_and_closed_converter_shape()
    {
        var classifier = typeof(ExceptionSeverityClassifier);
        Assert.True(classifier.IsPublic && classifier.IsAbstract && classifier.IsSealed);
        Func<Exception, AuditSeverity> classify = ExceptionSeverityClassifier.Classify;
        Assert.Equal(AuditSeverity.Error, classify(new InvalidOperationException()));

        var converter = typeof(NumericEnumConverter<>);
        Assert.True(converter.IsPublic && converter.IsSealed);
        JsonConverter<BodyCapture> active = new NumericEnumConverter<BodyCapture>();
        Assert.True(active.CanConvert(typeof(BodyCapture)));
        Assert.IsType<NumericEnumConverter<BodyCapture>>(JsonSerializerOptions.Default.GetConverter(typeof(BodyCapture)));
        Assert.IsType<NumericEnumConverter<AuditTag>>(JsonSerializerOptions.Default.GetConverter(typeof(AuditTag)));
    }

    [Fact]
    public void Severity_uses_the_outer_runtime_type_even_when_messages_and_inner_causes_match()
    {
        var canceled = new TaskCanceledException("Denied");
        var denied = new UnauthorizedAccessException("Denied", canceled);
        var marker = new object();
        denied.Data["marker"] = marker;

        Assert.Equal(3, (int)AuditSeverity.Information);
        Assert.Equal(4, (int)AuditSeverity.Warning);
        Assert.Equal(5, (int)AuditSeverity.Error);
        Assert.Equal(AuditSeverity.Warning, ExceptionSeverityClassifier.Classify(ex: denied));
        Assert.Equal(AuditSeverity.Information, ExceptionSeverityClassifier.Classify(canceled));
        Assert.Equal(AuditSeverity.Error, ExceptionSeverityClassifier.Classify(new AggregateException(canceled)));
        Assert.Equal(AuditSeverity.Error, ExceptionSeverityClassifier.Classify(new InvalidOperationException("Denied", canceled)));
        Assert.Equal(AuditSeverity.Information, ExceptionSeverityClassifier.Classify(new OperationCanceledException("Denied", denied)));
        Assert.Equal(AuditSeverity.Warning, ExceptionSeverityClassifier.Classify(new UnauthorizedAccessException("Denied")));
        Assert.Equal(AuditSeverity.Error, ExceptionSeverityClassifier.Classify(new TimeoutException("Denied")));
        Assert.Equal(AuditSeverity.Error, ExceptionSeverityClassifier.Classify(new IOException("Denied")));
        Assert.Equal(AuditSeverity.Error, ExceptionSeverityClassifier.Classify(null!));
        Assert.Equal(AuditSeverity.Warning, ExceptionSeverityClassifier.Classify(denied));

        Assert.Same(canceled, denied.InnerException);
        Assert.Equal("Denied", denied.Message);
        Assert.Same(marker, denied.Data["marker"]);
        Assert.Single(denied.Data);
    }

    [Fact]
    public void Cancellation_subclass_keeps_its_token_and_severity_before_and_after_cancellation()
    {
        using var source = new CancellationTokenSource();
        var failure = new DerivedCancellationException(source.Token);
        Assert.Equal(AuditSeverity.Information, ExceptionSeverityClassifier.Classify(failure));
        Assert.False(source.IsCancellationRequested);
        source.Cancel();
        Assert.Equal(AuditSeverity.Information, ExceptionSeverityClassifier.Classify(failure));
        Assert.Equal(source.Token, failure.CancellationToken);
        Assert.True(failure.CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public void A_shared_denial_key_and_canceled_inner_failure_do_not_override_the_exception_family()
    {
        const string key = "Access.Denied";
        var inner = new TaskCanceledException();
        var denial = new LocalizedUnauthorizedAccessException(key, inner);
        var missing = new LocalizedKeyNotFoundException(key, inner);
        var denialMetadata = (denial.MessageKey, denial.MessageArgs, denial.ResourceSource);
        var missingMetadata = (missing.MessageKey, missing.MessageArgs, missing.ResourceSource);

        Assert.Equal(AuditSeverity.Warning, ExceptionSeverityClassifier.Classify(denial));
        Assert.Equal(AuditSeverity.Error, ExceptionSeverityClassifier.Classify(missing));
        Assert.Equal(AuditSeverity.Error, ExceptionSeverityClassifier.Classify(new UnauthorizedException(key, inner)));
        Assert.Equal(AuditSeverity.Error, ExceptionSeverityClassifier.Classify(new ForbiddenException(key, inner)));
        Assert.Equal(denialMetadata, (denial.MessageKey, denial.MessageArgs, denial.ResourceSource));
        Assert.Equal(missingMetadata, (missing.MessageKey, missing.MessageArgs, missing.ResourceSource));
        Assert.Same(inner, denial.InnerException);
        Assert.Same(inner, missing.InnerException);
    }

    [Theory]
    [InlineData(AuditSeverity.Information, true, true, true)]
    [InlineData(AuditSeverity.Warning, false, true, true)]
    [InlineData(AuditSeverity.Error, false, false, true)]
    [InlineData(AuditSeverity.Critical, false, false, false)]
    public void Classifier_levels_order_against_the_configured_inclusive_minimum(
        AuditSeverity minimum, bool cancellation, bool denial, bool ordinary)
    {
        var options = new AuditHttpOptions();
        Assert.Equal(AuditSeverity.Error, options.MinExceptionSeverity);
        options.MinExceptionSeverity = minimum;
        Assert.Equal(minimum, options.MinExceptionSeverity);
        Assert.Equal(cancellation, ExceptionSeverityClassifier.Classify(new TaskCanceledException()) >= options.MinExceptionSeverity);
        Assert.Equal(denial, ExceptionSeverityClassifier.Classify(new UnauthorizedAccessException()) >= options.MinExceptionSeverity);
        Assert.Equal(ordinary, ExceptionSeverityClassifier.Classify(new IOException()) >= options.MinExceptionSeverity);
    }

    [Fact]
    public void The_two_flag_types_keep_their_wire_bit_assignments()
    {
        Assert.Equal(typeof(int), Enum.GetUnderlyingType(typeof(BodyCapture)));
        Assert.Equal(typeof(int), Enum.GetUnderlyingType(typeof(AuditTag)));
        Assert.True(typeof(BodyCapture).IsDefined(typeof(FlagsAttribute), false));
        Assert.True(typeof(AuditTag).IsDefined(typeof(FlagsAttribute), false));
        Assert.Equal("[0,1,2,3]", JsonSerializer.Serialize(new[]
        {
            BodyCapture.None, BodyCapture.Request, BodyCapture.Response, BodyCapture.Both
        }));
        Assert.Equal("[0,1,2,4,8,16,32,64]", JsonSerializer.Serialize(new[]
        {
            AuditTag.None, AuditTag.PiiMasked, AuditTag.OutOfQuota, AuditTag.Sampled,
            AuditTag.RetainedLong, AuditTag.HealthCheck, AuditTag.Authentication, AuditTag.Authorization
        }));
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("3", 3)]
    [InlineData("4", 4)]
    [InlineData("-1", -1)]
    [InlineData("2147483648", int.MinValue)]
    [InlineData("4294967297", 1)]
    [InlineData("-9223372036854775808", 0)]
    [InlineData("9223372036854775807", -1)]
    [InlineData("\"\"", 0)]
    [InlineData("\" \\t\\u00A0 \"", 0)]
    [InlineData("\" bOth \"", 3)]
    [InlineData("\"Request, response, Request\"", 3)]
    [InlineData("\" +003 \"", 3)]
    [InlineData("\"-1\"", -1)]
    [InlineData("\"4\"", 4)]
    [InlineData("\"-2147483648\"", int.MinValue)]
    [InlineData("\"2147483647\"", int.MaxValue)]
    public void Legacy_strings_and_integer_tokens_have_distinct_ranges(string json, int expected)
    {
        Assert.Equal((BodyCapture)expected, ReadToken<BodyCapture>(json));
        var value = JsonSerializer.Deserialize<BodyCapture>(json);
        Assert.Equal((BodyCapture)expected, value);
        Assert.Equal(expected.ToString(CultureInfo.InvariantCulture), JsonSerializer.Serialize(value));
    }

    [Theory]
    [InlineData("\"piimasked, AUTHORIZATION\"", 65)]
    [InlineData("65", 65)]
    [InlineData("128", 128)]
    [InlineData("193", 193)]
    public void Tag_masks_preserve_named_and_unknown_bits(string json, int expected)
    {
        var mask = JsonSerializer.Deserialize<AuditTag>(json);
        Assert.Equal((AuditTag)expected, mask);
        Assert.Equal(mask, ReadToken<AuditTag>(json));
        Assert.Equal(expected.ToString(CultureInfo.InvariantCulture), WriteToken(mask));
        Assert.Equal(expected.ToString(CultureInfo.InvariantCulture), JsonSerializer.Serialize(mask));
    }

    [Fact]
    public void Reading_a_scalar_leaves_the_next_array_element_to_the_caller()
    {
        const string json = "[1,\"Request, Response\",-1,4]";
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        var converter = new NumericEnumConverter<BodyCapture>();
        Assert.True(reader.Read());
        Assert.Equal(JsonTokenType.StartArray, reader.TokenType);
        foreach (var expected in new[] { 1, 3, -1, 4 })
        {
            Assert.True(reader.Read());
            var token = reader.TokenType;
            var consumed = reader.BytesConsumed;
            var actual = converter.Read(reader: ref reader, typeToConvert: typeof(BodyCapture), options: JsonSerializerOptions.Default);
            Assert.Equal((BodyCapture)expected, actual);
            Assert.Equal(token, reader.TokenType);
            Assert.Equal(consumed, reader.BytesConsumed);
        }
        Assert.True(reader.Read());
        Assert.Equal(JsonTokenType.EndArray, reader.TokenType);
        Assert.False(reader.Read());

        var values = JsonSerializer.Deserialize<BodyCapture[]>(json);
        Assert.Equal("[1,3,-1,4]", JsonSerializer.Serialize(values));
    }

    [Fact]
    public void A_direct_read_uses_the_closed_enum_even_with_mismatched_type_and_missing_options()
    {
        var reader = new Utf8JsonReader("\"Request\""u8);
        Assert.True(reader.Read());
        var value = new NumericEnumConverter<BodyCapture>().Read(ref reader, typeof(AuditTag), null!);
        Assert.Equal(BodyCapture.Request, value);
    }

    [Theory]
    [InlineData("\"invalid\"")]
    [InlineData("\"Request, 2\"")]
    [InlineData("\"1, 2\"")]
    [InlineData("\"Request,\"")]
    [InlineData("\"1.0\"")]
    [InlineData("\"1e0\"")]
    [InlineData("\"0x1\"")]
    [InlineData("\"\\u0660\\u0661\"")]
    public void Invalid_quoted_labels_raise_an_argument_error_without_a_parameter_name(string json)
    {
        var direct = Assert.Throws<ArgumentException>(() => ReadToken<BodyCapture>(json));
        var serialized = Assert.Throws<ArgumentException>(() => JsonSerializer.Deserialize<BodyCapture>(json));
        Assert.Null(direct.ParamName);
        Assert.Null(serialized.ParamName);
    }

    [Theory]
    [InlineData("\"2147483648\"")]
    [InlineData("\"-2147483649\"")]
    public void Out_of_range_quoted_int32_values_do_not_wrap(string json)
    {
        Assert.Throws<OverflowException>(() => ReadToken<BodyCapture>(json));
        Assert.Throws<OverflowException>(() => JsonSerializer.Deserialize<BodyCapture>(json));
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("1.5")]
    [InlineData("1e0")]
    [InlineData("9223372036854775808")]
    [InlineData("-9223372036854775809")]
    public void Non_int64_numbers_get_a_serializer_location_and_preserve_the_format_cause(string json)
    {
        Assert.Throws<FormatException>(() => ReadToken<BodyCapture>(json));
        var failure = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<BodyCapture>(json));
        Assert.IsType<FormatException>(failure.InnerException);
        Assert.Equal("$", failure.Path);
        Assert.Equal(0L, failure.LineNumber);
        Assert.Equal((long)Encoding.UTF8.GetByteCount(json), failure.BytePositionInLine);
    }

    [Theory]
    [InlineData("null", 1, "Null")]
    [InlineData("true", 1, "True")]
    [InlineData("false", 1, "False")]
    [InlineData("{}", 1, "StartObject")]
    [InlineData("[]", 1, "StartArray")]
    [InlineData("0", 0, "None")]
    [InlineData("{\"key\":0}", 2, "PropertyName")]
    [InlineData("[]", 2, "EndArray")]
    [InlineData("{}", 2, "EndObject")]
    public void Direct_unexpected_token_diagnostics_identify_the_enum_and_have_no_location(
        string json, int steps, string token)
    {
        var failure = Assert.Throws<JsonException>(() => ReadToken<BodyCapture>(json, steps));
        Assert.Equal($"Unexpected token {token} when reading BodyCapture.", failure.Message);
        Assert.Null(failure.Path);
        Assert.Null(failure.LineNumber);
        Assert.Null(failure.BytePositionInLine);
        Assert.Null(failure.InnerException);
        var tagFailure = Assert.Throws<JsonException>(() => ReadToken<AuditTag>(json, steps));
        Assert.Equal($"Unexpected token {token} when reading AuditTag.", tagFailure.Message);
    }

    [Fact]
    public void Serializer_attaches_root_coordinates_and_handles_nullable_null_before_conversion()
    {
        var failure = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<BodyCapture>("true"));
        Assert.Equal("Unexpected token True when reading BodyCapture.", failure.Message);
        Assert.Equal("$", failure.Path);
        Assert.Equal(0L, failure.LineNumber);
        Assert.Equal(4L, failure.BytePositionInLine);
        Assert.Null(failure.InnerException);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<BodyCapture>("null"));
        Assert.Null(JsonSerializer.Deserialize<BodyCapture?>("null"));
    }

    [Theory]
    [InlineData("\"Request")]
    [InlineData("1 2")]
    public void Broken_documents_fail_at_the_serializer_boundary(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<BodyCapture>(json));
    }

    [Theory]
    [InlineData("-1", 255)]
    [InlineData("257", 1)]
    [InlineData("\"\"", 0)]
    [InlineData("\" \\t\\u00a0 \"", 0)]
    [InlineData("\"First, Second\"", 3)]
    [InlineData("\"255\"", 255)]
    public void An_unsigned_non_flags_enum_accepts_low_bits_blank_strings_and_combined_names(
        string json, int expected)
    {
        var options = OptionsFor<ByteChoice>();
        Assert.Equal((ByteChoice)expected, ReadToken<ByteChoice>(json));
        var value = JsonSerializer.Deserialize<ByteChoice>(json, options);
        Assert.Equal((ByteChoice)expected, value);
        Assert.Equal(expected.ToString(CultureInfo.InvariantCulture), JsonSerializer.Serialize(value, options));
    }

    [Theory]
    [InlineData("\"-1\"")]
    [InlineData("\"256\"")]
    public void Quoted_byte_values_observe_both_bounds(string json)
    {
        Assert.Throws<OverflowException>(() => ReadToken<ByteChoice>(json));
        Assert.Throws<OverflowException>(() => JsonSerializer.Deserialize<ByteChoice>(json, OptionsFor<ByteChoice>()));
    }

    [Fact]
    public void Integer_tokens_retain_the_low_bits_with_the_underlying_signedness()
    {
        AssertInteger("255", (SignedByteChoice)(-1), "-1");
        AssertInteger("32768", (SignedShortChoice)short.MinValue, "-32768");
        AssertInteger("-1", (UnsignedShortChoice)ushort.MaxValue, "65535");
        AssertInteger("-1", (UnsignedIntChoice)uint.MaxValue, "4294967295");
        AssertInteger("-9223372036854775808", (SignedLongChoice)long.MinValue, "-9223372036854775808");
        AssertInteger("9223372036854775807", (SignedLongChoice)long.MaxValue, "9223372036854775807");
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("\"18446744073709551615\"")]
    public void UInt64_maximum_can_be_read_but_cannot_be_written(string json)
    {
        var options = OptionsFor<WideChoice>();
        Assert.Equal(WideChoice.Maximum, ReadToken<WideChoice>(json));
        var value = JsonSerializer.Deserialize<WideChoice>(json, options);
        Assert.Equal(WideChoice.Maximum, value);
        Assert.Throws<OverflowException>(() => WriteToken(value));
        Assert.Throws<OverflowException>(() => JsonSerializer.Serialize(value, options));
    }

    [Fact]
    public void Writer_checks_for_null_before_converting_and_stops_exactly_above_int64_maximum()
    {
        var ordinary = Assert.Throws<ArgumentNullException>(() =>
            new NumericEnumConverter<BodyCapture>().Write(null!, BodyCapture.Both, JsonSerializerOptions.Default));
        Assert.Equal("writer", ordinary.ParamName);
        var converter = new NumericEnumConverter<WideChoice>();
        var failure = Assert.Throws<ArgumentNullException>(() =>
            converter.Write(writer: null!, value: WideChoice.FirstOverflow, options: JsonSerializerOptions.Default));
        Assert.Equal("writer", failure.ParamName);
        Assert.Equal("9223372036854775807", WriteToken(WideChoice.LargestWritable));
        Assert.Throws<OverflowException>(() => WriteToken(WideChoice.FirstOverflow));
        Assert.Throws<OverflowException>(() => JsonSerializer.Serialize(WideChoice.FirstOverflow, OptionsFor<WideChoice>()));
    }

    [Fact]
    public void Explicit_serializer_selection_keeps_numeric_and_label_based_output_distinct()
    {
        var numeric = OptionsFor<BodyCapture>();
        numeric.NumberHandling = JsonNumberHandling.WriteAsString;
        Assert.Equal("3", JsonSerializer.Serialize(BodyCapture.Both, numeric));
        Assert.Equal("3", WriteToken(BodyCapture.Both));
        Assert.Equal("65", WriteToken(AuditTag.PiiMasked | AuditTag.Authorization));

        var labels = new JsonSerializerOptions();
        labels.Converters.Add(new JsonStringEnumConverter<BodyCapture>());
        labels.Converters.Add(new JsonStringEnumConverter<AuditTag>());
        Assert.Equal("\"Both\"", JsonSerializer.Serialize(BodyCapture.Both, labels));
        var tags = new[] { AuditTag.None, AuditTag.PiiMasked, AuditTag.PiiMasked | AuditTag.Authorization, (AuditTag)128 };
        Assert.Equal("[\"None\",\"PiiMasked\",\"PiiMasked, Authorization\",128]", JsonSerializer.Serialize(tags, labels));
        Assert.Equal("[0,1,65,128]", JsonSerializer.Serialize(tags));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("tr-TR")]
    [InlineData("ar-SA")]
    [InlineData("fr-FR")]
    public void Contract_names_and_severity_remain_stable_across_ambient_cultures(string name)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
            var values = JsonSerializer.Deserialize<AuditTag[]>("[\"PIIMASKED, authorization\",\"-1234\",0,128]");
            Assert.Equal("[65,-1234,0,128]", JsonSerializer.Serialize(values));
            Assert.Equal(AuditSeverity.Warning, ExceptionSeverityClassifier.Classify(new UnauthorizedAccessException("Denied")));
            Assert.Equal(AuditSeverity.Error, ExceptionSeverityClassifier.Classify(new InvalidOperationException("Denied")));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    private static JsonSerializerOptions OptionsFor<T>() where T : struct, Enum
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new NumericEnumConverter<T>());
        return options;
    }

    private static void AssertInteger<T>(string json, T expected, string wire) where T : struct, Enum
    {
        var options = OptionsFor<T>();
        Assert.Equal(expected, ReadToken<T>(json));
        Assert.Equal(expected, JsonSerializer.Deserialize<T>(json, options));
        Assert.Equal(wire, WriteToken(expected));
        Assert.Equal(wire, JsonSerializer.Serialize(expected, options));
    }

    private static T ReadToken<T>(string json, int steps = 1) where T : struct, Enum
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        for (var i = 0; i < steps; i++)
        {
            Assert.True(reader.Read());
        }

        return new NumericEnumConverter<T>().Read(ref reader, typeof(T), JsonSerializerOptions.Default);
    }

    private static string WriteToken<T>(T value) where T : struct, Enum
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        new NumericEnumConverter<T>().Write(writer, value, JsonSerializerOptions.Default);
        writer.Flush();
        var reader = new Utf8JsonReader(buffer.WrittenSpan);
        Assert.True(reader.Read());
        Assert.Equal(JsonTokenType.Number, reader.TokenType);
        Assert.False(reader.Read());
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
