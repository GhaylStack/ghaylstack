using System.Reflection;
using System.Text;
using GhaylStack.Modules.Auditing;
using Microsoft.AspNetCore.Http;
using Preview = (object? Value, int Size);

namespace GhaylStack.Tests.Auditing.Acceptance;

// Internal compatibility diagnostics. These direct calls make no assertion about HTTP publication.
[Trait("Surface", "InternalReaderCompatibility")]
public sealed class AuditReaderCompatibilityTests
{
    private static readonly Func<HttpContext, int, CancellationToken, Task<Preview>> ReadRequest =
        Bind<HttpContext>("ReadRequestAsync");

    private static readonly Func<Stream, int, CancellationToken, Task<Preview>> ReadResponse =
        Bind<Stream>("ReadResponseAsync");

    [Fact]
    [Trait("Contract", "525-D01")]
    public async Task RequestReadsFromTheBeginningAndLeavesTheBodyReadyToReadAgain()
    {
        using var source = Input("[37]");
        source.Position = 2;
        var context = Request(source);
        var token = TestContext.Current.CancellationToken;
        var result = await ReadRequest(context, 16, token);

        VerifyArray(result);
        Assert.True(source.CanRead);
        Assert.Equal(0L, context.Request.Body.Position);
        var bytes = new byte[4];
        await context.Request.Body.ReadExactlyAsync(bytes, token);
        var intact = bytes.AsSpan().SequenceEqual("[37]"u8);
        Assert.True(intact, "Rewound request body");
    }

    [Fact]
    [Trait("Contract", "525-D01")]
    public async Task ResponseReadsFromZeroAndRestoresTheOriginalCursor()
    {
        using var source = Input("[37]");
        source.Position = 2;
        var result = await ReadResponse(source, 16, TestContext.Current.CancellationToken);

        VerifyArray(result);
        Assert.True(source.CanRead);
        Assert.Equal(2L, source.Position);
    }

    [Fact]
    [Trait("Contract", "525-D01")]
    public async Task ResponseRestoresTheOriginalCursorAfterAnInputFailure()
    {
        using var source = new ProbeStream("[37]", failRead: true) { Position = 2 };
        await Assert.ThrowsAsync<IOException>(
            () => ReadResponse(source, 16, TestContext.Current.CancellationToken));
        Assert.True(source.CanRead);
        Assert.Equal(2L, source.Position);
    }

    [Fact]
    [Trait("Contract", "525-D01")]
    public async Task ForwardOnlyResponseNeedsNeitherLengthNorPosition()
    {
        using var source = new ProbeStream("[37]", seekable: false);
        var result = await ReadResponse(source, 16, TestContext.Current.CancellationToken);

        VerifyArray(result);
        Assert.True(source.CanRead);
        Assert.Equal(4, source.BytesConsumed);
    }

    [Fact]
    [Trait("Contract", "525-D01")]
    public async Task BothReadersRejectMissingInput()
    {
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentNullException>(() => ReadRequest(null!, 16, token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ReadResponse(null!, 16, token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Contract", "525-D01")]
    public async Task PreCancellationConsumesNoBytesEvenWhenTheReaderCanRewind(bool request)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        using var source = new ProbeStream("[37]");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadPreviewAsync(request, source, 16, cancellation.Token));
        Assert.Equal(0, source.BytesConsumed);
        Assert.True(source.CanRead);
    }

    [Fact]
    [Trait("Contract", "525-D02")]
    public async Task ADeclaredZeroLengthSuppressesEvenAPopulatedRequestBody()
    {
        using var source = Input("[37]");
        var context = Request(source);
        context.Request.ContentLength = 0;
        VerifyEmpty(await ReadRequest(context, 16, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Contract", "525-D02")]
    public async Task EmptyInputsAndNonpositiveBudgetsHaveNoPreview(bool request)
    {
        var token = TestContext.Current.CancellationToken;
        using var empty = Input(string.Empty);
        VerifyEmpty(await ReadPreviewAsync(request, empty, 16, token));
        VerifyEmpty(await ReadPreviewAsync(request, Stream.Null, 16, token));
        using var input = Input("[37]");
        VerifyEmpty(await ReadPreviewAsync(request, input, 0, token));
        VerifyEmpty(await ReadPreviewAsync(request, input, -1, token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Contract", "525-D02")]
    public async Task OneLookaheadByteDistinguishesCompleteJsonFromABoundedPrefix(bool request)
    {
        var token = TestContext.Current.CancellationToken;
        using var complete = Input("{}");
        var exact = await ReadPreviewAsync(request, complete, 2, token);
        Assert.Equal(2, exact.Size);
        Assert.Empty(ObjectPreview(exact));

        using var longer = Input("{} x");
        var prefix = await ReadPreviewAsync(request, longer, 2, token);
        Assert.Equal(3, prefix.Size);
        var hasPrefix = TextPreview(prefix).Contains("{}", StringComparison.Ordinal);
        Assert.True(hasPrefix, "Bounded text preview");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Contract", "525-D02")]
    public async Task MaximumPositiveBudgetStillReadsASmallSource(bool request)
    {
        using var source = Input("[37]");
        var result = await ReadPreviewAsync(request, source, int.MaxValue, TestContext.Current.CancellationToken);
        VerifyArray(result);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 128)]
    [InlineData(false, 1)]
    [InlineData(false, 128)]
    [Trait("Contract", "525-D03")]
    public async Task StructuredValuesRetainTheirTypesEvenAcrossSplitUtf8Sequences(bool request, int maximumRead)
    {
        const string text = """{"MixedCase":[true,false,null,"غ🌾",-37,2.75]}""";
        using var source = new ProbeStream(text, maximumRead: maximumRead);
        var result = await ReadPreviewAsync(request, source, 128, TestContext.Current.CancellationToken);

        Assert.Equal(Encoding.UTF8.GetByteCount(text), result.Size);
        var root = ObjectPreview(result);
        Assert.Equal("MixedCase", Assert.Single(root.Keys));
        var array = Assert.IsAssignableFrom<IEnumerable<object?>>(root["MixedCase"]);
        Assert.Collection(array,
            item => Assert.True(Assert.IsType<bool>(item)),
            item => Assert.False(Assert.IsType<bool>(item)),
            item => Assert.Null(item),
            item => Assert.Equal("غ🌾", Assert.IsType<string>(item)),
            item => Assert.Equal(-37L, Assert.IsType<long>(item)),
            item =>
            {
                var fraction = Assert.IsType<double>(item);
                Assert.True(double.IsFinite(fraction));
                Assert.Equal(2.75, fraction);
            });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Contract", "525-D03")]
    public async Task JsonNullRetainsTheObservedSize(bool request)
    {
        using var source = Input("null");
        var result = await ReadPreviewAsync(request, source, 16, TestContext.Current.CancellationToken);
        Assert.Null(result.Value);
        Assert.Equal(4, result.Size);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Contract", "525-D04")]
    public async Task UnstructuredDuplicateAndNonfiniteDataUseTheTextCompatibilityShape(bool request)
    {
        string[] samples = ["plain sample", """{"item":1,"item":2}""", "1e9999"];
        foreach (var sample in samples)
        {
            await VerifyTextAsync(request, sample, sample, TestContext.Current.CancellationToken);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Contract", "525-D04")]
    public async Task TextLimitKeepsCompleteCharactersAndAddsASuffixOnlyWhenNeeded(bool request)
    {
        const string suffix = ".(truncated)";
        var token = TestContext.Current.CancellationToken;
        var boundary = new string('q', 2000);
        await VerifyTextAsync(request, boundary, boundary, token);
        await VerifyTextAsync(request, boundary + "z", boundary + suffix, token);
        var shorter = boundary[..^1];
        await VerifyTextAsync(request, shorter + "🌾", shorter + suffix, token);
    }

    private static Func<T, int, CancellationToken, Task<Preview>> Bind<T>(string name)
    {
        const string typeName = "GhaylStack.Modules.Auditing.HttpBodyReader";
        const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public;
        var reader = typeof(Audit).Assembly.GetType(typeName, throwOnError: true)!;
        var method = reader.GetMethod(name, flags, [typeof(T), typeof(int), typeof(CancellationToken)])
            ?? throw new MissingMethodException(typeName, name);
        return method.CreateDelegate<Func<T, int, CancellationToken, Task<Preview>>>();
    }

    private static Task<Preview> ReadPreviewAsync(bool request, Stream source, int maxBytes, CancellationToken token) =>
        request ? ReadRequest(Request(source), maxBytes, token) : ReadResponse(source, maxBytes, token);

    private static MemoryStream Input(string text) => new(Encoding.UTF8.GetBytes(text), writable: false);

    private static DefaultHttpContext Request(Stream source)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = source;
        context.Request.ContentLength = source.Length;
        return context;
    }

    private static void VerifyArray(Preview result)
    {
        Assert.Equal(4, result.Size);
        var array = Assert.IsAssignableFrom<IEnumerable<object?>>(result.Value);
        Assert.Equal(37L, Assert.IsType<long>(Assert.Single(array)));
    }

    private static void VerifyEmpty(Preview result)
    {
        Assert.Null(result.Value);
        Assert.Equal(0, result.Size);
    }

    private static IReadOnlyDictionary<string, object?> ObjectPreview(Preview result) =>
        Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(result.Value);

    private static string TextPreview(Preview result)
    {
        var preview = ObjectPreview(result);
        Assert.Equal("text", Assert.Single(preview.Keys));
        return Assert.IsType<string>(preview["text"]);
    }

    private static async Task VerifyTextAsync(bool request, string input, string expected, CancellationToken token)
    {
        using var source = Input(input);
        var result = await ReadPreviewAsync(request, source, 4096, token);
        Assert.Equal(Encoding.UTF8.GetByteCount(input), result.Size);
        var intact = string.Equals(expected, TextPreview(result), StringComparison.Ordinal);
        Assert.True(intact, "Compatibility text");
    }

    // Record consumed bytes independently of the cursor, which can be restored on exit.
    private sealed class ProbeStream(string text, bool seekable = true, bool failRead = false, int maximumRead = int.MaxValue) : Stream
    {
        private readonly MemoryStream _source = Input(text);

        internal int BytesConsumed { get; private set; }
        public override bool CanRead => _source.CanRead;
        public override bool CanSeek => seekable && _source.CanSeek;
        public override bool CanWrite => false;
        public override long Length => CanSeek ? _source.Length : throw new NotSupportedException();

        public override long Position
        {
            get => CanSeek ? _source.Position : throw new NotSupportedException();
            set
            {
                if (!CanSeek)
                {
                    throw new NotSupportedException();
                }

                _source.Position = value;
            }
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            CanSeek ? _source.Seek(offset, origin) : throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (failRead)
            {
                throw new IOException("Synthetic read failure");
            }

            var read = _source.Read(buffer[..Math.Min(buffer.Length, maximumRead)]);
            BytesConsumed += read;
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            cancellationToken.IsCancellationRequested
                ? ValueTask.FromCanceled<int>(cancellationToken)
                : ValueTask.FromResult(Read(buffer.Span));

        public override void Flush() => _source.Flush();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _source.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
