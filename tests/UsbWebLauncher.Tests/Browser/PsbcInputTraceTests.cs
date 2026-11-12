using System.Text.Json;
using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class PsbcInputTraceTests
{
    private static readonly Uri Login = new("https://corpebank.psbc.com/#/login");

    [Fact]
    public void NeverEvaluatesScriptsBeforeSuccessfulBankDocumentLoad()
    {
        var navigation = new PsbcInputTraceNavigation();
        Assert.False(navigation.CanObserve(Login));
        navigation.Starting(2);
        Assert.False(navigation.CanObserve(Login));
        navigation.Completed(2, false, 412, Login);
        Assert.False(navigation.CanObserve(Login));
        Assert.Equal(PsbcTraceNavigationState.Challenge, navigation.State(Login));
        navigation.Starting(4);
        Assert.False(navigation.CanObserve(Login));
        navigation.Completed(4, true, 200, Login);
        Assert.True(navigation.CanObserve(Login));
        Assert.Equal(PsbcTraceNavigationState.Ready, navigation.State(Login));
    }

    [Fact]
    public void NewNavigationImmediatelyDisablesScriptsAndIgnoresLateCompletions()
    {
        var navigation = new PsbcInputTraceNavigation();
        navigation.Starting(2);
        navigation.Completed(2, true, 200, Login);
        Assert.True(navigation.CanObserve(Login));
        navigation.Starting(4);
        navigation.Completed(2, true, 200, Login);
        Assert.False(navigation.CanObserve(Login));
        navigation.Completed(4, false, 412, Login);
        Assert.False(navigation.CanObserve(Login));
    }

    [Fact]
    public void OnlyObservesLoginRouteOnSuccessfullyLoadedBankDocument()
    {
        var navigation = new PsbcInputTraceNavigation();
        navigation.Starting(2);
        navigation.Completed(2, true, 200, new Uri("https://corpebank.psbc.com/"));
        Assert.False(navigation.CanObserve(new Uri("https://corpebank.psbc.com/")));
        Assert.True(navigation.CanObserve(Login));
        Assert.False(navigation.CanObserve(new Uri("https://corpebank.psbc.com/#/index")));
        Assert.False(navigation.CanObserve(new Uri("https://example.com/#/login")));
    }

    [Theory]
    [InlineData(false, 200, "https://corpebank.psbc.com/#/login")]
    [InlineData(true, 412, "https://corpebank.psbc.com/#/login")]
    [InlineData(true, 0, "https://corpebank.psbc.com/#/login")]
    [InlineData(true, 200, "https://example.com/#/login")]
    public void FailedOrForeignDocumentNeverEnablesObservation(bool success, int status, string source)
    {
        var navigation = new PsbcInputTraceNavigation();
        navigation.Starting(2);
        navigation.Completed(2, success, status, new Uri(source));
        Assert.False(navigation.CanObserve(Login));
    }

    private static Dictionary<string, object> Sample() => new()
    {
        ["fieldState"] = "present", ["maskState"] = "empty",
        ["documentFocused"] = true, ["fieldFocused"] = true,
        ["connected"] = 1, ["stopped"] = 0, ["busy"] = 1
    };

    private static string Json(Dictionary<string, object> sample) =>
        JsonSerializer.Serialize(new[] { sample });

    [Fact]
    public void AcceptsOnlyContentFreeTypedSamples()
    {
        var sample = Assert.Single(PsbcInputTrace.Parse(Json(Sample())));
        Assert.Equal(PsbcTraceFieldState.Present, sample.FieldState);
        Assert.Equal(PsbcTraceMaskState.Empty, sample.MaskState);
        Assert.True(sample.FieldFocused);
    }

    [Theory]
    [InlineData("eventType", "SYNTHETIC_SECRET")]
    [InlineData("eventType", "keydown")]
    [InlineData("elapsedMs", -1)]
    [InlineData("elapsedMs", 600001)]
    [InlineData("maskLength", 65)]
    [InlineData("maskLength", -2)]
    [InlineData("maskLength", "SYNTHETIC_SECRET")]
    [InlineData("maskLength", 0)]
    [InlineData("key", "SYNTHETIC_SECRET")]
    [InlineData("keyCode", 65)]
    [InlineData("trusted", true)]
    [InlineData("fieldState", "SYNTHETIC_SECRET")]
    [InlineData("fieldState", 2)]
    [InlineData("maskState", "SYNTHETIC_SECRET")]
    [InlineData("maskState", 0)]
    [InlineData("documentFocused", "SYNTHETIC_SECRET")]
    [InlineData("connected", 2)]
    [InlineData("busy", "SYNTHETIC_SECRET")]
    [InlineData("extraSecret", "SYNTHETIC_SECRET")]
    public void RejectsUnexpectedPropertiesTypesOrRanges(string key, object value)
    {
        var sample = Sample();
        sample[key] = value;
        Assert.Empty(PsbcInputTrace.Parse(Json(sample)));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("not json")]
    [InlineData("[{}]")]
    public void MalformedDataIsIgnored(string json) => Assert.Empty(PsbcInputTrace.Parse(json));

    [Fact]
    public void BoundsInputAndBatchSize()
    {
        Assert.Empty(PsbcInputTrace.Parse(new string(' ', 65537)));
        Assert.Empty(PsbcInputTrace.Parse(JsonSerializer.Serialize(Enumerable.Repeat(Sample(), 129))));
    }

    [Fact]
    public void LegacyPerKeyPayloadIsRejected()
    {
        Assert.Empty(PsbcInputTrace.Parse("""
            [{"eventType":"keydown","elapsedMs":20,"maskLength":0,"documentFocused":true,
            "fieldFocused":true,"trusted":true,"connected":1,"stopped":0,"busy":1}]
            """));
    }

    [Fact]
    public void SerializedTraceContainsOnlyCategoricalStateAndNoPerKeyData()
    {
        var sample = Assert.Single(PsbcInputTrace.Parse(Json(Sample())));
        var json = PsbcInputTrace.Serialize(PsbcTraceEvent.State, 1, PsbcTraceNavigationState.Ready, sample);
        Assert.NotNull(json);
        using var document = JsonDocument.Parse(json);
        var state = document.RootElement.GetProperty("sample");
        Assert.Equal(new[] { "FieldState", "MaskState", "DocumentFocused", "FieldFocused",
            "Connected", "Stopped", "Busy" }, state.EnumerateObject().Select(x => x.Name));
        Assert.Equal("Empty", state.GetProperty("MaskState").GetString());
        Assert.DoesNotContain("elapsedMs", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("length", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("keydown", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WriterRejectsInvalidCategoriesEvenWithoutParser()
    {
        var sample = Assert.Single(PsbcInputTrace.Parse(Json(Sample())));
        Assert.Null(PsbcInputTrace.Serialize((PsbcTraceEvent)99, 0, PsbcTraceNavigationState.Ready));
        Assert.Null(PsbcInputTrace.Serialize(PsbcTraceEvent.State, -1, PsbcTraceNavigationState.Ready));
        Assert.Null(PsbcInputTrace.Serialize(PsbcTraceEvent.State, 0, (PsbcTraceNavigationState)99));
        Assert.Null(PsbcInputTrace.Serialize(PsbcTraceEvent.State, 0, PsbcTraceNavigationState.Ready,
            sample with { MaskState = (PsbcTraceMaskState)99 }));
        Assert.Null(PsbcInputTrace.Serialize(PsbcTraceEvent.State, 0, PsbcTraceNavigationState.Ready,
            sample with { Connected = 65 }));
    }

    [Theory]
    [InlineData("missing", "unavailable")]
    [InlineData("ambiguous", "unavailable")]
    [InlineData("present", "nonempty")]
    [InlineData("present", "invalid")]
    public void ObservationCanReportMissingControlOrCategoricalInput(string field, string mask)
    {
        var sample = Sample();
        sample["fieldState"] = field;
        sample["maskState"] = mask;
        Assert.Single(PsbcInputTrace.Parse(Json(sample)));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("true", false)]
    [InlineData("automatic", false)]
    [InlineData("manual", true)]
    public void ObservationRequiresExplicitManualMode(string? value, bool expected) =>
        Assert.Equal(expected, PsbcInputTrace.IsManualMode(value));
}
