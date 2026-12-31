using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using GhaylStack.Framework.Core;
using GhaylStack.Framework.Storage;
using Xunit;

namespace Framework.Tests.Storage;

public sealed class UploadReferenceContractTests
{
    // Persisted fixtures are deliberately independent of the key factory.
    private const string AtlasPath = "uploads/mapcase8/";
    private const string ZeroId = "00000000000000000000000000000000";
    private const string AtlasKey = AtlasPath + ZeroId + "_A-b.7.png";
    private const string QuillKey = "uploads/quill/abcdef0123456789ffffffffffffffff____.png";
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._-";

    [Fact]
    public void PublicSurfacePreservesConstantsAndCallableSignatures()
    {
        const string publicRoot = StorageVisibilityRoot.Public;
        const string privateRoot = StorageVisibilityRoot.Private;
        const string uploadRoot = StorageUploadKeys.UploadBasePath;
        Assert.Equal("public/", publicRoot);
        Assert.Equal("private/", privateRoot);
        Assert.Equal("uploads", uploadRoot);

        foreach (var type in new[] { typeof(StorageVisibilityRoot), typeof(StorageUploadKeys) })
        {
            Assert.Equal("GhaylStack.Framework.Storage", type.Assembly.GetName().Name);
            Assert.Equal("GhaylStack.Framework.Storage", type.Namespace);
            Assert.True(type.IsPublic && type.IsSealed && type.IsAbstract);
        }

        Func<string> folder = StorageUploadKeys.FolderFor<Atlas>;
        Func<string, string> sanitize = StorageUploadKeys.SanitizeFileName;
        Func<string, string> issue = StorageUploadKeys.NewKey<Atlas>;
        Func<string?, bool> classify = StorageUploadKeys.IsUploadOf<Atlas>;
        AssertSignature(folder.Method, typeof(string), generic: true);
        AssertSignature(sanitize.Method, typeof(string), generic: false, "fileName");
        AssertSignature(issue.Method, typeof(string), generic: true, "fileName");
        AssertSignature(classify.Method, typeof(bool), generic: true, "storedValue", NullabilityState.Nullable);
    }

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("ar-EG")]
    public void DurableFoldersUseOnlyTheDirectNameAndInvariantCasing(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            Assert.Equal("mapcase8", StorageUploadKeys.FolderFor<Atlas>());
            Assert.Equal("quill", StorageUploadKeys.FolderFor<Quill>());
            Assert.Equal("insert", StorageUploadKeys.FolderFor<Insert>());
            Assert.Equal("inkdrawer", StorageUploadKeys.FolderFor<InkDrawer>());
            Assert.Equal("i7_n_____", StorageUploadKeys.FolderFor<Mosaic>());
            var key = StorageUploadKeys.NewKey<Mosaic>(fileName: "I.IMG");
            AssertIssued(key, "i7_n_____", "I.IMG");
            Assert.True(StorageUploadKeys.IsUploadOf<Mosaic>(storedValue: key));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void DifferentAliasesCanShareTheSameFolderAndReferences()
    {
        const string saved = "uploads/old_ledger/" + ZeroId + "_-";
        Assert.Equal("old_ledger", StorageUploadKeys.FolderFor<Journal>());
        Assert.Equal("old_ledger", StorageUploadKeys.FolderFor<Register>());
        Assert.True(StorageUploadKeys.IsUploadOf<Journal>(saved));
        Assert.True(StorageUploadKeys.IsUploadOf<Register>(saved));
        Assert.True(StorageUploadKeys.IsUploadOf<Register>(StorageUploadKeys.NewKey<Journal>("stamp")));
    }

    [Fact]
    public void EmptyAliasIsIssuedVerbatimButCannotIdentifyAnUpload()
    {
        Assert.Empty(StorageUploadKeys.FolderFor<BlankPlate>());
        var key = StorageUploadKeys.NewKey<BlankPlate>("ink");
        AssertIssued(key, string.Empty, "ink");
        Assert.False(StorageUploadKeys.IsUploadOf<BlankPlate>(key));
    }

    [Fact]
    public void NullFileNameHasItsOwnArgumentError()
    {
        Assert.Throws<ArgumentNullException>("fileName", () => StorageUploadKeys.SanitizeFileName(fileName: null!));
        Assert.Throws<ArgumentNullException>("fileName", () => StorageUploadKeys.NewKey<Atlas>(fileName: null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\u00A0")]
    [InlineData("\u2003")]
    [InlineData("\r\n\u3000")]
    public void EmptyOrWhitespaceFileNamesAreInvalidArguments(string input)
    {
        Assert.Throws<ArgumentException>("fileName", () => StorageUploadKeys.SanitizeFileName(input));
        Assert.Throws<ArgumentException>("fileName", () => StorageUploadKeys.NewKey<Atlas>(input));
    }

    [Theory]
    [InlineData(Alphabet, Alphabet)]
    [InlineData("../P 5.pNg", ".._P_5.pNg")]
    [InlineData(@"D:\A\\B//C", "D__A__B__C")]
    [InlineData(" a%2Fb+c@d ", "_a_2Fb_c_d_")]
    [InlineData("ورق.PNG", "___.PNG")]
    [InlineData("R\U0001F642ت.PDF", "R___.PDF")]
    [InlineData("é.txt", "_.txt")]
    [InlineData("e\u0301.txt", "e_.txt")]
    [InlineData("\u200B", "_")]
    [InlineData(".png", ".png")]
    [InlineData("-", "-")]
    [InlineData("_", "_")]
    [InlineData(".", ".", false)]
    [InlineData("..", "..", false)]
    [InlineData("q.", "q.", false)]
    public void EntireSanitizedNameIsIssuedEvenWhenTheStoredPathWillFail(
        string input, string expected, bool recognized = true)
    {
        AssertFileName(input, expected, recognized);
    }

    [Fact]
    public void DirectStringCallsPreserveOnePositionPerUtf16CodeUnit()
    {
        // Keep ill-formed strings out of attribute metadata and discovery display names.
        AssertFileName("\uD800", "_");
        AssertFileName("a\uDFFFz", "a_z");
        AssertFileName("X\0Z", "X_Z");

        var units = new char[char.MaxValue + 1];
        for (var i = 0; i < units.Length; i++)
        {
            units[i] = (char)i;
        }

        var expected = units.Select(c => Alphabet.Contains(c, StringComparison.Ordinal) ? c : '_').ToArray();
        Assert.Equal(new string(expected), StorageUploadKeys.SanitizeFileName(new string(units)));
    }

    [Theory]
    [InlineData(222)]
    [InlineData(223)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(260)]
    [InlineData(261)]
    [InlineData(2049)]
    public void LogicalNamesDoNotAdoptPersistenceOrFileSystemLimits(int length)
    {
        var name = new string('Z', length - 4) + ".png";
        AssertFileName(name, name);
    }

    [Fact]
    public void RepeatedAndConcurrentIssuanceProducesDistinctRoundTrippableKeys()
    {
        const string name = "R\U0001F642ت.PDF";
        var keys = new string[66];
        keys[0] = StorageUploadKeys.NewKey<Atlas>(name);
        keys[1] = StorageUploadKeys.NewKey<Atlas>(name);
        Parallel.For(2, keys.Length, i => keys[i] = StorageUploadKeys.NewKey<Atlas>(name));

        Assert.Distinct(keys);
        Assert.All(keys, key =>
        {
            AssertIssued(key, "mapcase8", "R___.PDF");
            Assert.True(StorageUploadKeys.IsUploadOf<Atlas>(key));
            Assert.False(StorageUploadKeys.IsUploadOf<Quill>(key));
        });
    }

    [Fact]
    public void HistoricalIdentifiersNeedNoVersionOrVariantBits()
    {
        Assert.True(StorageUploadKeys.IsUploadOf<Atlas>(AtlasKey));
        Assert.False(StorageUploadKeys.IsUploadOf<Quill>(AtlasKey));
        Assert.True(StorageUploadKeys.IsUploadOf<Quill>(QuillKey));
        Assert.False(StorageUploadKeys.IsUploadOf<Atlas>(QuillKey));
    }

    [Theory]
    [InlineData("/" + AtlasKey)]
    [InlineData("public/" + AtlasKey)]
    [InlineData("private/" + AtlasKey)]
    [InlineData("/vault/public/" + AtlasKey)]
    [InlineData("/مجلد/" + AtlasKey)]
    [InlineData("my%20archive/" + AtlasKey)]
    [InlineData("http://cdn.example.invalid/" + AtlasKey)]
    [InlineData("https://cdn.example.invalid:8443/bucket/public/" + AtlasKey + "?path=/v#part")]
    [InlineData("%75ploads/map%63ase8/" + ZeroId + "%5F%41")]
    [InlineData(AtlasPath + ZeroId + "__")]
    [InlineData(AtlasPath + ZeroId + "_-")]
    [InlineData(AtlasPath + ZeroId + "_8")]
    public void ClassificationAllowsSafePrefixesAndOneLayerOfEscaping(string reference)
    {
        Assert.True(StorageUploadKeys.IsUploadOf<Atlas>(reference));
        Assert.False(StorageUploadKeys.IsUploadOf<Quill>(reference));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t ")]
    [InlineData("\u2003" + AtlasKey)]
    [InlineData(AtlasKey + " ")]
    [InlineData(AtlasKey + "/")]
    [InlineData("//" + AtlasKey)]
    [InlineData("prefix//" + AtlasKey)]
    [InlineData(AtlasKey + "?v=2")]
    [InlineData("/" + AtlasKey + "#part")]
    [InlineData("D:/" + AtlasKey)]
    [InlineData("ftp://cdn.example.invalid/" + AtlasKey)]
    [InlineData("https:///" + AtlasKey)]
    [InlineData("http://[invalid/" + AtlasKey)]
    [InlineData("https://viewer@cdn.example.invalid/" + AtlasKey)]
    [InlineData("https://@cdn.example.invalid/" + AtlasKey)]
    [InlineData("https://%63dn.example.invalid/" + AtlasKey)]
    public void InvalidReferencesReturnFalseWithoutArgumentErrors(string? reference)
    {
        Assert.False(StorageUploadKeys.IsUploadOf<Atlas>(storedValue: reference));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("%2E")]
    [InlineData(".%2e")]
    [InlineData("%2e%2E")]
    [InlineData("end.")]
    [InlineData("end%20")]
    [InlineData("end ")]
    [InlineData("x%2fy")]
    [InlineData("x%5Cy")]
    [InlineData("x%252Fy")]
    [InlineData("x%25y")]
    [InlineData("x%Q0y")]
    [InlineData("x%0")]
    [InlineData("x%00y")]
    [InlineData("x%7Fy")]
    [InlineData("x%C2%85y")]
    [InlineData("x%3Ay")]
    [InlineData("x%3Fy")]
    [InlineData("x%23y")]
    public void UnsafeSegmentsFailBeforeWebAddressNormalization(string segment)
    {
        var path = $"archive/{segment}/{AtlasKey}";
        Assert.False(StorageUploadKeys.IsUploadOf<Atlas>(path));
        Assert.False(StorageUploadKeys.IsUploadOf<Atlas>("https://cdn.example.invalid/" + path));
    }

    [Fact]
    public void ForbiddenCharactersInPrefixesFailLiterallyAndWhenEscaped()
    {
        foreach (var c in "\\:?#<>\"|*\t\r\n\0\u001F\u007F\u0085")
        {
            Assert.False(StorageUploadKeys.IsUploadOf<Atlas>($"a{c}b/{AtlasKey}"));
            var escaped = Uri.EscapeDataString(char.ToString(c));
            Assert.False(StorageUploadKeys.IsUploadOf<Atlas>($"a{escaped}b/{AtlasKey}"));
        }
    }

    [Theory]
    [InlineData("Uploads/mapcase8/" + ZeroId + "_a")]
    [InlineData("uploads/Mapcase8/" + ZeroId + "_a")]
    [InlineData(AtlasPath + "0123456789abcdef0123456789abcde_a")]
    [InlineData(AtlasPath + ZeroId + "0_a")]
    [InlineData(AtlasPath + "0123456789abcdef0123456789abcdeF_a")]
    [InlineData(AtlasPath + "0123456789abcdef0123456789abcdeg_a")]
    [InlineData(AtlasPath + ZeroId + "a")]
    [InlineData(AtlasPath + ZeroId + "-a")]
    [InlineData(AtlasPath + ZeroId + "_")]
    [InlineData(AtlasPath + ZeroId + "_aب")]
    [InlineData(AtlasPath + ZeroId + "_a b")]
    [InlineData(AtlasPath + ZeroId + "_a%20b")]
    [InlineData(AtlasPath + ZeroId + "_a+b")]
    [InlineData(AtlasKey + "%2e")]
    [InlineData(AtlasKey + "/extra")]
    public void FinalThreeSegmentsMustMatchExactly(string reference)
    {
        Assert.False(StorageUploadKeys.IsUploadOf<Atlas>(reference));
    }

    private static void AssertFileName(string input, string expected, bool recognized = true)
    {
        Assert.Equal(expected, StorageUploadKeys.SanitizeFileName(fileName: input));
        var key = StorageUploadKeys.NewKey<Atlas>(fileName: input);
        AssertIssued(key, "mapcase8", expected);
        Assert.Equal(recognized, StorageUploadKeys.IsUploadOf<Atlas>(key));
        Assert.False(StorageUploadKeys.IsUploadOf<Quill>(key));
    }

    private static void AssertIssued(string key, string folder, string suffix)
    {
        var prefix = $"uploads/{folder}/";
        Assert.StartsWith(prefix, key, StringComparison.Ordinal);
        var leaf = key.AsSpan(prefix.Length);
        Assert.Equal(33 + suffix.Length, leaf.Length);
        Assert.True(Guid.TryParseExact(leaf[..32], "N", out var id));
        Assert.Equal(4, id.Version);
        Assert.True(leaf[16] is '8' or '9' or 'a' or 'b');
        Assert.Equal($"{prefix}{id:N}_{suffix}", key);
    }

    private static void AssertSignature(MethodInfo method, Type result, bool generic,
        string? parameter = null, NullabilityState inputState = NullabilityState.NotNull)
    {
        var annotations = new NullabilityInfoContext();
        Assert.True(method.IsPublic && method.IsStatic);
        Assert.Equal(result, method.ReturnType);
        Assert.Equal(NullabilityState.NotNull, annotations.Create(method.ReturnParameter).ReadState);
        Assert.Equal(generic, method.IsGenericMethod);
        if (generic)
        {
            var argument = Assert.Single(method.GetGenericMethodDefinition().GetGenericArguments());
            Assert.Equal(GenericParameterAttributes.ReferenceTypeConstraint, argument.GenericParameterAttributes);
            Assert.Empty(argument.GetGenericParameterConstraints());
        }

        if (parameter is null)
        {
            Assert.Empty(method.GetParameters());
            return;
        }

        var input = Assert.Single(method.GetParameters());
        Assert.Equal(parameter, input.Name);
        Assert.Equal(typeof(string), input.ParameterType);
        Assert.Equal(inputState, annotations.Create(input).ReadState);
    }

    [StoredName("MapCase8")]
    private class Atlas { }

    private sealed class Insert : Atlas { }

    private sealed class Quill { }

    [StoredName(null!)]
    private sealed class InkDrawer { }

    [StoredName("I7.Néب\U0001F642+")]
    private sealed class Mosaic { }

    [StoredName("Old+Ledger")]
    private sealed class Journal { }

    [StoredName("old.ledger")]
    private sealed class Register { }

    [StoredName("")]
    private sealed class BlankPlate { }
}
