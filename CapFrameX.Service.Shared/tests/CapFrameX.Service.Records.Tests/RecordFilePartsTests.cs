namespace CapFrameX.Service.Records.Tests;

/// <summary>What the database keeps of a capture file: its parts, letter by letter.</summary>
public sealed class RecordFilePartsTests
{
    [Fact]
    public void Every_part_is_the_text_it_was()
    {
        var text = RecordFileParts.Read(
            """
            { "Hash": "a", "Info": { "GameName": "Dööm \u00e4 \"x\"", "New": [1, {"a": 2}] }, "Extra": {"Runs": [1]},
              "Runs": [
                { "Hash": "r", "CaptureData": {"MsBetweenPresents": [16.60, 1.0E-05]}, "SensorData2": {"/cpu/0": {"Values": [1.0]}},
                  "RTSSFrameTimes": [1,2], "PmdGpuPower": [300.5], "PmdCpuPower": [], "PmdSystemPower": null, "SampleTime": 7, "Later": {"x": [[]]} },
                { "CaptureData": null }
              ] }
            """);

        Assert.Equal("""{ "GameName": "Dööm \u00e4 \"x\"", "New": [1, {"a": 2}] }""", text.Info);
        Assert.Equal(
            [
                new RecordRunParts("""{"MsBetweenPresents": [16.60, 1.0E-05]}""", """{"/cpu/0": {"Values": [1.0]}}""", "[1,2]", "[300.5]", "[]", null),
                new RecordRunParts(null, null, null, null, null, null),
            ],
            text.Runs);
    }

    [Fact]
    public void Today_s_sensor_data_goes_before_that_of_old_and_either_will_do()
    {
        var text = RecordFileParts.Read("""{"Runs":[{"SensorData2":{"a":{}},"SensorData":{"b":[]}},{"SensorData2":null,"SensorData":{"b":[]}}]}""");

        Assert.Equal(["""{"a":{}}""", """{"b":[]}"""], text.Runs.Select(run => run.SensorData));
        Assert.Null(text.Info);
    }

    [Fact]
    public void Names_count_in_any_case_as_they_do_to_the_model()
    {
        var text = RecordFileParts.Read("""{"info":{"a":1},"runs":[{"captureData":{"b":2},"rtssFrameTimes":[3]}]}""");

        Assert.Equal("""{"a":1}""", text.Info);
        Assert.Equal(("""{"b":2}""", "[3]"), (text.Runs[0].CaptureData, text.Runs[0].RtssFrameTimes));
    }

    [Fact]
    public void A_comma_too_many_and_a_comment_are_no_harm()
    {
        var text = RecordFileParts.Read("{ // by hand\n \"Info\": {\"a\": 1,}, \"Runs\": [ {\"CaptureData\": [1,],}, ], }");

        Assert.Equal("""{"a": 1,}""", text.Info);
        Assert.Equal("[1,]", Assert.Single(text.Runs).CaptureData);
    }

    [Fact]
    public void What_only_the_models_parser_takes_is_written_anew()
    {
        var text = RecordFileParts.Read("""{'Info':{'When':'2026-09-20T18:10:00.0000000Z'},'Runs':[{'CaptureData':[1.5,NaN]}]}""");

        // The date as it was, and not as the PC would write it.
        Assert.Equal("""{"When":"2026-09-20T18:10:00.0000000Z"}""", text.Info);
        Assert.Equal("""[1.5,"NaN"]""", text.Runs[0].CaptureData);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"Runs":null}""")]
    [InlineData("""{"Runs":{"CaptureData":1}}""")]
    public void What_has_no_runs_has_none(string content) => Assert.Empty(RecordFileParts.Read(content).Runs);
}
