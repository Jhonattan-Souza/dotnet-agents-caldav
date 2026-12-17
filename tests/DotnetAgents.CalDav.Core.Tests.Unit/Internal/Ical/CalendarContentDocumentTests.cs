using System.Text;
using DotnetAgents.CalDav.Core.Internal.Ical;
using DotnetAgents.CalDav.Core.Models;
using Shouldly;
using Xunit;

namespace DotnetAgents.CalDav.Core.Tests.Unit.Internal.Ical;

public sealed class CalendarContentDocumentTests
{
    [Fact]
    public void Parse_UnfoldsRawBytesBeforeStrictUtf8DecodingAndReplaysAuthority()
    {
        var prefix = Encoding.UTF8.GetBytes("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:u1\r\nSUMMARY:Caf");
        var suffix = Encoding.UTF8.GetBytes("\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        byte[] bytes = [.. prefix, 0xc3, (byte)'\r', (byte)'\n', (byte)' ', 0xa9, .. suffix];

        var document = CalendarContentDocument.Parse(bytes);

        document.Properties.Single(property => property.Name == "SUMMARY").RawEncodedValue.ShouldBe("Café");
        document.Replay().ShouldBe(bytes);
    }

    [Fact]
    public void Parse_PreservesFoldedSlicesUnknownValuesAndRepeatedParameterOccurrences()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nDESCRIPTION:Ol\u00e1 \ud83c\udf0d and a long value\r\n continued exactly\r\n\r\nX-LINK;X-LABEL=One,one;X-LABEL=TWO;VALUE=URI:https://example.test/a,b;c\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var bytes = Encoding.UTF8.GetBytes(content);

        var document = CalendarContentDocument.Parse(bytes);
        var property = document.Properties.Single(item => item.Name == "X-LINK");

        document.Replay().ShouldBe(bytes);
        property.ComponentPath.Select(item => (item.Name, item.Occurrence)).ShouldBe(
            [("VCALENDAR", 0), ("VEVENT", 0)]);
        property.Parameters.Select(item => (item.Name, string.Join('|', item.Values))).ShouldBe(
            [("X-LABEL", "One|one"), ("X-LABEL", "TWO"), ("VALUE", "URI")]);
        property.ValueType.ShouldBe(CalendarPropertyValueType.Uri);
        property.RawEncodedValue.ShouldBe("https://example.test/a,b;c");
        property.OriginalSlice.ShouldBe("X-LINK;X-LABEL=One,one;X-LABEL=TWO;VALUE=URI:https://example.test/a,b;c\r\n");
        document.Properties.Single(item => item.Name == "DESCRIPTION").OriginalSlice.ShouldContain("\r\n continued exactly\r\n");
    }

    [Fact]
    public void ReplayForOccurrenceEvaluation_PreservesEveryObservanceRecurrenceDate()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VTIMEZONE\r\nTZID:Private/Zone\r\nBEGIN:STANDARD\r\n"
            + "DTSTART:20261025T030000\r\nTZOFFSETFROM:+0200\r\nTZOFFSETTO:+0100\r\n"
            + "RDATE:20271031T030000\r\nRDATE;VALUE=DATE-TIME:20281029T030000\r\n"
            + "RDATE;VALUE=PERIOD:20291028T030000/20291028T040000\r\n"
            + "END:STANDARD\r\nEND:VTIMEZONE\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\n"
            + "DTSTART;TZID=Private/Zone:20260816T090000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        document.ReplayForOccurrenceEvaluation().ShouldBe(Encoding.UTF8.GetBytes(content));
        document.ReplayForTypedValidation().ShouldBe(Encoding.UTF8.GetBytes(content));
    }

    [Fact]
    public void TypedReplayRetainsEntityPeriodWhileOccurrenceReplayDelegatesItToTheLocalEvaluator()
    {
        const string periodLine = "RDATE;VALUE=PERIOD:20260816T100000Z/PT1H\r\n";
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\n"
            + "DTSTART:20260816T090000Z\r\n" + periodLine
            + "END:VEVENT\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        Encoding.UTF8.GetString(document.ReplayForTypedValidation()).ShouldContain(periodLine);
        Encoding.UTF8.GetString(document.ReplayForOccurrenceEvaluation()).ShouldNotContain(periodLine);
        Encoding.UTF8.GetString(document.ReplayForProjectionValidation()).ShouldNotContain(periodLine);
    }

    [Fact]
    public void LosslessEditorPreservesRangeLocalTimeZoneAndUnknownContentWithoutIcalNetRegeneration()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VTIMEZONE\r\nTZID:Private/Office\r\nX-ZONE:keep\r\nBEGIN:STANDARD\r\n"
            + "DTSTART:19700101T000000\r\nTZOFFSETFROM:+0100\r\nTZOFFSETTO:+0100\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\n"
            + "RECURRENCE-ID;RANGE=THISANDFUTURE;TZID=Private/Office:20260816T090000\r\n"
            + "DTSTART;TZID=Private/Office:20260816T100000\r\nSUMMARY:old\r\nX-ENTITY:keep\r\n"
            + "END:VEVENT\r\nEND:VCALENDAR\r\n";
        var bytes = Encoding.UTF8.GetBytes(content);
        var document = CalendarContentDocument.Parse(bytes);
        var eventPath = document.Components.Single(component =>
            component.Path.Select(part => part.Name).SequenceEqual(new[] { "VCALENDAR", "VEVENT" })).Path;

        var edited = document.ReplaceSinglePropertyValue(eventPath, "SUMMARY", "new");

        document.Replay().ShouldBe(bytes);
        Encoding.UTF8.GetString(edited).ShouldBe(
            content.Replace("SUMMARY:old\r\n", "SUMMARY:new\r\n", StringComparison.Ordinal));
    }

    [Fact]
    public void LosslessAuthorityRetainsMultipleRulesDatesExclusionsAndOverridesInOriginalOrder()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + "RRULE:FREQ=DAILY;COUNT=4\r\nRRULE:FREQ=WEEKLY;COUNT=2\r\n"
            + "RDATE:20260818T090000Z\r\nRDATE:20260819T090000Z\r\nEXDATE:20260817T090000Z\r\nEND:VEVENT\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nRECURRENCE-ID:20260818T090000Z\r\n"
            + "DTSTART:20260818T100000Z\r\nEND:VEVENT\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nRECURRENCE-ID:20260819T090000Z\r\n"
            + "DTSTART:20260819T110000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var bytes = Encoding.UTF8.GetBytes(content);

        var document = CalendarContentDocument.Parse(bytes);

        document.Replay().ShouldBe(bytes);
        document.Properties.Where(property => property.Name is "RRULE" or "RDATE" or "EXDATE" or "RECURRENCE-ID")
            .Select(property => $"{property.Name}:{property.RawEncodedValue}")
            .ShouldBe([
                "RRULE:FREQ=DAILY;COUNT=4",
                "RRULE:FREQ=WEEKLY;COUNT=2",
                "RDATE:20260818T090000Z",
                "RDATE:20260819T090000Z",
                "EXDATE:20260817T090000Z",
                "RECURRENCE-ID:20260818T090000Z",
                "RECURRENCE-ID:20260819T090000Z"
            ]);
    }

    [Fact]
    public void ProjectionReplayExcludesValidatedUnsupportedExtensionsWithoutChangingAuthority()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + "SUMMARY:kept\r\nATTENDEE;X-P=one:urn:uuid:guest\r\n"
            + "STRUCTURED-DATA;VALUE=URI:https://example.test/data\r\n"
            + "BEGIN:PARTICIPANT\r\nPARTICIPANT-TYPE:SPEAKER\r\nUID:p1\r\nEND:PARTICIPANT\r\n"
            + "END:VEVENT\r\nEND:VCALENDAR\r\n";
        var bytes = Encoding.UTF8.GetBytes(content);
        var document = CalendarContentDocument.Parse(bytes);

        document.Replay().ShouldBe(bytes);
        var replay = Encoding.UTF8.GetString(document.ReplayForProjectionValidation());
        replay.ShouldContain("SUMMARY:kept\r\n");
        replay.ShouldNotContain("ATTENDEE;X-P=one:urn:uuid:guest\r\n");
        replay.ShouldNotContain("STRUCTURED-DATA");
        replay.ShouldNotContain("BEGIN:PARTICIPANT");
    }

    [Fact]
    public void Parse_DecodesRfc6868ParameterEscapesInOnePass()
    {
        const string content = "BEGIN:VCALENDAR\r\nX-PROP;X-P=^^n,^n,^',^^:value\r\nEND:VCALENDAR\r\n";

        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        document.Properties.Single().Parameters.Single().Values.ShouldBe(["^n", "\n", "\"", "^"]);
    }

    [Theory]
    [InlineData(CalendarPropertyValueType.Uri, "ATTACH,ATTENDEE,CALENDAR-ADDRESS,CONCEPT,ORGANIZER,TZURL,URL")]
    [InlineData(CalendarPropertyValueType.DateTime, "ACKNOWLEDGED,COMPLETED,CREATED,DTEND,DTSTAMP,DTSTART,DUE,EXDATE,LAST-MODIFIED,RDATE,RECURRENCE-ID")]
    [InlineData(CalendarPropertyValueType.Duration, "DURATION,TRIGGER")]
    [InlineData(CalendarPropertyValueType.Integer, "PERCENT-COMPLETE,PRIORITY,REPEAT,SEQUENCE")]
    [InlineData(CalendarPropertyValueType.Float, "GEO")]
    [InlineData(CalendarPropertyValueType.Period, "FREEBUSY")]
    [InlineData(CalendarPropertyValueType.Recur, "EXRULE,RRULE")]
    [InlineData(CalendarPropertyValueType.Text, "ACTION,CALSCALE,CATEGORIES,CLASS,COLOR,COMMENT,CONTACT,DESCRIPTION,LOCATION,METHOD,NAME,PARTICIPANT-TYPE,PRODID,PROXIMITY,REFID,REQUEST-STATUS,RESOURCES,RESOURCE-TYPE,STATUS,SUMMARY,TRANSP,TZID,TZNAME,UID,VERSION")]
    [InlineData(CalendarPropertyValueType.Uid, "RELATED-TO")]
    public void GetDefaultValueType_ExhaustivelyClassifiesRegisteredFrozenValues(
        CalendarPropertyValueType expected,
        string propertyNames)
    {
        foreach (var propertyName in propertyNames.Split(','))
        {
            CalendarContentDocument.IsRegisteredPropertyName(propertyName).ShouldBeTrue();
            CalendarContentDocument.GetDefaultValueType(propertyName).ShouldBe(expected);
        }
    }

    [Theory]
    [InlineData("CONFERENCE")]
    [InlineData("IMAGE")]
    [InlineData("LINK")]
    [InlineData("REFRESH-INTERVAL")]
    [InlineData("SOURCE")]
    [InlineData("STRUCTURED-DATA")]
    [InlineData("STYLED-DESCRIPTION")]
    public void GetDefaultValueType_PreservesRegisteredNoDefaultValuesAsUnknown(string propertyName)
    {
        CalendarContentDocument.IsRegisteredPropertyName(propertyName).ShouldBeTrue();
        CalendarContentDocument.HasNoDefaultValueType(propertyName).ShouldBeTrue();
        CalendarContentDocument.GetDefaultValueType(propertyName).ShouldBe(CalendarPropertyValueType.Unknown);
    }

    [Theory]
    [InlineData("TEXT", CalendarPropertyValueType.Text)]
    [InlineData("URI", CalendarPropertyValueType.Uri)]
    [InlineData("CAL-ADDRESS", CalendarPropertyValueType.Uri)]
    [InlineData("DATE", CalendarPropertyValueType.Date)]
    [InlineData("DATE-TIME", CalendarPropertyValueType.DateTime)]
    [InlineData("DURATION", CalendarPropertyValueType.Duration)]
    [InlineData("INTEGER", CalendarPropertyValueType.Integer)]
    [InlineData("FLOAT", CalendarPropertyValueType.Float)]
    [InlineData("PERIOD", CalendarPropertyValueType.Period)]
    [InlineData("RECUR", CalendarPropertyValueType.Recur)]
    [InlineData("BINARY", CalendarPropertyValueType.Binary)]
    [InlineData("UID", CalendarPropertyValueType.Uid)]
    [InlineData("XML-REFERENCE", CalendarPropertyValueType.XmlReference)]
    [InlineData("X-UNKNOWN", CalendarPropertyValueType.Unknown)]
    public void Parse_ClassifiesEveryFrozenExplicitValueType(
        string explicitValue,
        CalendarPropertyValueType expected)
    {
        var content = $"BEGIN:VCALENDAR\r\nX-PROP;VALUE={explicitValue}:value\r\nEND:VCALENDAR\r\n";

        var property = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content)).Properties.Single();

        property.ValueType.ShouldBe(expected);
    }

    [Theory]
    [InlineData("TZOFFSETFROM")]
    [InlineData("TZOFFSETTO")]
    public void GetDefaultValueType_KeepsUtcOffsetsRegisteredButFrozenUnknown(string propertyName)
    {
        CalendarContentDocument.IsRegisteredPropertyName(propertyName).ShouldBeTrue();
        CalendarContentDocument.GetDefaultValueType(propertyName).ShouldBe(CalendarPropertyValueType.Unknown);
    }

    [Theory]
    [InlineData("BEGIN:VCALENDAR\rEND:VCALENDAR\r\n")]
    [InlineData("BEGIN:VCALENDAR\r")]
    [InlineData(" SUMMARY:value\r\n")]
    [InlineData("BEGIN:VCALENDAR\r\nMALFORMED\r\nEND:VCALENDAR\r\n")]
    [InlineData("X-PROP:value\r\n")]
    [InlineData("BEGIN:VCALENDAR\r\n")]
    [InlineData("BEGIN:X_BAD\r\nEND:X_BAD\r\n")]
    [InlineData("END:VCALENDAR\r\n")]
    [InlineData("BEGIN:VCALENDAR\r\nEND:VEVENT\r\n")]
    [InlineData("BEGIN:VCALENDAR\r\nX-PROP;PARAM:value\r\nEND:VCALENDAR\r\n")]
    [InlineData("BEGIN:VCALENDAR\r\nX-PROP;BAD_PARAM=value:value\r\nEND:VCALENDAR\r\n")]
    [InlineData("BEGIN:VCALENDAR\r\nA.B.C:value\r\nEND:VCALENDAR\r\n")]
    [InlineData("BEGIN:VCALENDAR\r\nBAD_NAME:value\r\nEND:VCALENDAR\r\n")]
    public void Parse_RejectsMalformedContentLineStructure(string content)
    {
        Should.Throw<FormatException>(() => CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content)));
    }

    [Theory]
    [InlineData("new\rvalue")]
    [InlineData("new\nvalue")]
    public void ReplaceSinglePropertyValue_RejectsPhysicalLineBreaks(string replacement)
    {
        const string content = "BEGIN:VCALENDAR\r\nSUMMARY:old\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        Should.Throw<ArgumentException>(() =>
            document.ReplaceSinglePropertyValue(document.Components.Single().Path, "SUMMARY", replacement));
    }

    [Theory]
    [InlineData("DESCRIPTION:other\r\n")]
    [InlineData("SUMMARY:one\r\nSUMMARY:two\r\n")]
    public void ReplaceSinglePropertyValue_RequiresExactlyOneAddressedOccurrence(string properties)
    {
        var content = $"BEGIN:VCALENDAR\r\n{properties}END:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        Should.Throw<InvalidOperationException>(() =>
            document.ReplaceSinglePropertyValue(document.Components.Single().Path, "SUMMARY", "new"));
    }

    [Fact]
    public void SetOrClearSingleProperty_RejectsAmbiguousSingleton()
    {
        const string content = "BEGIN:VCALENDAR\r\nSUMMARY:one\r\nSUMMARY:two\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        Should.Throw<InvalidOperationException>(() => document.SetOrClearSingleProperty(
            document.Components.Single().Path,
            "SUMMARY",
            "new"));
    }

    [Fact]
    public void SetOrClearSingleProperty_ClearingAbsentPropertyReplaysExactBytes()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nEND:VCALENDAR\r\n";
        var bytes = Encoding.UTF8.GetBytes(content);
        var document = CalendarContentDocument.Parse(bytes);

        var edited = document.SetOrClearSingleProperty(document.Components.Single().Path, "SUMMARY", null);

        edited.ShouldBe(bytes);
    }

    [Fact]
    public void SetOrClearSingleProperty_AppendsUsingTheComponentLineEnding()
    {
        const string content = "BEGIN:VCALENDAR\nEND:VCALENDAR\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        var edited = document.SetOrClearSingleProperty(document.Components.Single().Path, "SUMMARY", "new");

        Encoding.UTF8.GetString(edited).ShouldBe("BEGIN:VCALENDAR\nSUMMARY:new\nEND:VCALENDAR\n");
    }

    [Fact]
    public void SetOrClearSinglePropertySlice_RejectsAmbiguousSingleton()
    {
        const string content = "BEGIN:VCALENDAR\r\nSUMMARY:one\r\nSUMMARY:two\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        Should.Throw<InvalidOperationException>(() => document.SetOrClearSinglePropertySlice(
            document.Components.Single().Path,
            "SUMMARY",
            "SUMMARY:new\r\n"));
    }

    [Theory]
    [InlineData(null, "BEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n")]
    [InlineData("SUMMARY:new\r\n", "BEGIN:VCALENDAR\r\nSUMMARY:new\r\nEND:VCALENDAR\r\n")]
    public void SetOrClearSinglePropertySlice_HandlesAbsentSingleton(string? slice, string expected)
    {
        const string content = "BEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        var edited = document.SetOrClearSinglePropertySlice(
            document.Components.Single().Path,
            "SUMMARY",
            slice);

        Encoding.UTF8.GetString(edited).ShouldBe(expected);
    }

    [Theory]
    [InlineData("DESCRIPTION:new\r\n")]
    [InlineData("SUMMARY:one\r\nDESCRIPTION:two\r\n")]
    [InlineData("SUMMARY\r\n")]
    public void SetSinglePropertySlicePreservingParameters_RejectsInvalidReplacementSlice(string slice)
    {
        const string content = "BEGIN:VCALENDAR\r\nSUMMARY:old\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        Should.Throw<ArgumentException>(() => document.SetSinglePropertySlicePreservingParameters(
            document.Components.Single().Path,
            "SUMMARY",
            slice,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData("tail\\", "tail\\")]
    [InlineData("line\\Nnext", "line\nnext")]
    [InlineData("escaped\\,comma", "escaped,comma")]
    public void DecodeText_DecodesEscapesWithoutDroppingTrailingBackslash(string encoded, string expected)
    {
        CalendarContentDocument.DecodeText(encoded).ShouldBe(expected);
    }

    [Fact]
    public void ReplaceSinglePropertyValue_PreservesLfFoldedHeaderPrefix()
    {
        const string content = "BEGIN:VCALENDAR\nSUMMARY;X-LABEL=first\n continued:old\nEND:VCALENDAR\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        var edited = document.ReplaceSinglePropertyValue(document.Components.Single().Path, "SUMMARY", "new");

        Encoding.UTF8.GetString(edited).ShouldBe("BEGIN:VCALENDAR\nSUMMARY;X-LABEL=first\n continued:new\nEND:VCALENDAR\n");
    }

    [Fact]
    public void Project_TreatsUnsupportedRootEntityComponentAsOpaqueEvenWhenItIsEmpty()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:vevent\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nEND:vevent\r\nBEGIN:VJOURNAL\r\nEND:VJOURNAL\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["unsupported_entity_component"]);
    }

    [Fact]
    public void Project_TreatsAnEmptyAdditionalEntityAsOpaque()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["entity_uid_invalid"]);
    }

    [Fact]
    public void Project_TreatsRepeatedSingletonPropertyAsOpaque()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nSUMMARY:one\r\nSUMMARY:two\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["singleton_property_repeated"]);
    }

    [Fact]
    public void Project_DecodesTextEscapesInOnePass()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nSUMMARY:literal\\\\n and newline\\n\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Event);
        result.Projection.Summary.ShouldBe("literal\\n and newline\n");
    }

    [Fact]
    public void ReplaceSinglePropertyValue_ChangesOnlyTheAddressedSlice()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nX-ROOT;X-P=one,two:keep\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nSUMMARY;X-LABEL=\"quoted:\r\n parameter\":old and\r\n folded\r\nATTACH;VALUE=URI:https://example.test/inert\r\nBEGIN:VALARM\r\nACTION:DISPLAY\r\nDESCRIPTION:keep nested\r\nTRIGGER:-PT15M\r\nEND:VALARM\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));
        var path = document.Components.Single(component => component.Path.Count == 2).Path;

        var edited = document.ReplaceSinglePropertyValue(path, "SUMMARY", "new\\, exact");

        Encoding.UTF8.GetString(edited).ShouldBe(content.Replace("parameter\":old and\r\n folded\r\n", "parameter\":new\\, exact\r\n", StringComparison.Ordinal));
    }

    [Fact]
    public void ReplaceSinglePropertyValue_PreservesUnrelatedFoldInsideUtf8Sequence()
    {
        var prefix = Encoding.UTF8.GetBytes(
            "BEGIN:VCALENDAR\r\nSUMMARY:old\r\nDESCRIPTION:Caf");
        var suffix = Encoding.UTF8.GetBytes("\r\nEND:VCALENDAR\r\n");
        byte[] original = [.. prefix, 0xc3, (byte)'\r', (byte)'\n', (byte)' ', 0xa9, .. suffix];
        var document = CalendarContentDocument.Parse(original);

        var edited = document.ReplaceSinglePropertyValue(
            document.Components.Single().Path,
            "SUMMARY",
            "new");

        var expectedPrefix = Encoding.UTF8.GetBytes(
            "BEGIN:VCALENDAR\r\nSUMMARY:new\r\nDESCRIPTION:Caf");
        byte[] expected = [.. expectedPrefix, 0xc3, (byte)'\r', (byte)'\n', (byte)' ', 0xa9, .. suffix];
        edited.ShouldBe(expected);
    }

    [Fact]
    public void ReplaceSinglePropertyValue_PreservesAddressedHeaderFoldWhenAnotherFoldSplitsUtf8()
    {
        var prefix = Encoding.UTF8.GetBytes(
            "BEGIN:VCALENDAR\r\nSUMMARY;LANGUAGE=en\r\n :old\r\nDESCRIPTION:Caf");
        var suffix = Encoding.UTF8.GetBytes("\r\nEND:VCALENDAR\r\n");
        byte[] original = [.. prefix, 0xc3, (byte)'\r', (byte)'\n', (byte)' ', 0xa9, .. suffix];
        var document = CalendarContentDocument.Parse(original);

        var edited = document.ReplaceSinglePropertyValue(
            document.Components.Single().Path,
            "SUMMARY",
            "new");

        var expectedPrefix = Encoding.UTF8.GetBytes(
            "BEGIN:VCALENDAR\r\nSUMMARY;LANGUAGE=en\r\n :new\r\nDESCRIPTION:Caf");
        byte[] expected = [.. expectedPrefix, 0xc3, (byte)'\r', (byte)'\n', (byte)' ', 0xa9, .. suffix];
        edited.ShouldBe(expected);
    }

    [Fact]
    public void ReplaceSinglePropertyValue_PreservesNamedNestedAndUnknownCorpusByteForByte()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VTIMEZONE\r\nTZID:America/New_York\r\nBEGIN:STANDARD\r\nDTSTART:19701101T020000\r\nRRULE:FREQ=YEARLY;BYMONTH=11;BYDAY=1SU\r\nTZOFFSETFROM:-0400\r\nTZOFFSETTO:-0500\r\nTZNAME:EST\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\nBEGIN:X-SUPPORT\r\nX-META:kept\r\nEND:X-SUPPORT\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART;TZID=America/New_York:20260816T090000\r\nSUMMARY:old\r\nX-REPEAT:first\r\nX-REPEAT:second\r\nITEM1.X-UNKNOWN;X-P=one;X-P=two,three:keep exactly\r\nBEGIN:X-NESTED\r\nX-VALUE:untouched\r\nEND:X-NESTED\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));
        var eventPath = document.Components.Single(component => component.Path.Count == 2 && component.Path[1].Name == "VEVENT").Path;

        var projection = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));
        projection.Projection.Kind.ShouldBe(
            CalendarResourceProjectionKind.Event,
            string.Join(',', projection.Diagnostics.Select(diagnostic => diagnostic.Code)));

        var edited = document.ReplaceSinglePropertyValue(eventPath, "SUMMARY", "new");

        Encoding.UTF8.GetString(edited).ShouldBe(content.Replace("SUMMARY:old\r\n", "SUMMARY:new\r\n", StringComparison.Ordinal));
        document.Properties.Single(property => property.Name == "X-UNKNOWN").Parameters.Count.ShouldBe(2);
        document.Properties.Count(property => property.Name == "X-REPEAT").ShouldBe(2);
        document.Components.ShouldContain(component => component.Path.Select(part => part.Name).SequenceEqual(new[] { "VCALENDAR", "VTIMEZONE", "STANDARD" }));
        document.Components.ShouldContain(component => component.Path.Select(part => part.Name).SequenceEqual(new[] { "VCALENDAR", "VEVENT", "X-NESTED" }));
    }

    [Fact]
    public void Project_PermitsUnknownRootSupportingComponentAlongsideEvent()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:X-SUPPORT\r\nX-META:kept\r\nEND:X-SUPPORT\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nSUMMARY:projectable\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Event);
        result.Properties.Single(property => property.Name == "X-META").RawEncodedValue.ShouldBe("kept");
    }

    [Fact]
    public void Project_RejectsEntityComponentNestedUnderUnknownComponent()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nEND:VEVENT\r\nBEGIN:X-SUPPORT\r\nBEGIN:VTODO\r\nUID:u2\r\nEND:VTODO\r\nEND:X-SUPPORT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["known_component_topology_invalid"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("BEGIN:X-ROOT\r\nEND:X-ROOT\r\n")]
    [InlineData("BEGIN:VCALENDAR\r\nEND:VCALENDAR\r\nBEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n")]
    public void Project_RejectsInvalidCalendarRootCardinality(string content)
    {
        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Diagnostics.Select(item => item.Code).ShouldBe(["calendar_component_cardinality"]);
    }

    [Fact]
    public void Project_RejectsMixedDirectEntityKinds()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nEND:VEVENT\r\nBEGIN:VTODO\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nEND:VTODO\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Projection.EntityUid.ShouldBeNull();
        result.Projection.Summary.ShouldBeNull();
        result.Diagnostics.Count.ShouldBe(1);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["mixed_entity_kinds"]);
    }

    [Fact]
    public void Project_RejectsEventWithoutStart()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Diagnostics.Select(item => item.Code).ShouldBe(["entity_start_invalid"]);
    }

    [Fact]
    public void Project_PermitsTodoWithoutStart()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VTODO\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nEND:VTODO\r\nEND:VCALENDAR\r\n";

        CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content)).Projection.Kind
            .ShouldBe(CalendarResourceProjectionKind.Todo);
    }

    [Fact]
    public void Project_RejectsTwoMasterEntities()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260817T090000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Projection.EntityUid.ShouldBeNull();
        result.Diagnostics.Count.ShouldBe(1);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["entity_master_cardinality"]);
    }

    [Fact]
    public void Project_OneMasterOverrideAndTimeZoneIsOneProjectableAggregate()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VTIMEZONE\r\nTZID:Private/Office\r\nBEGIN:STANDARD\r\nDTSTART:19700101T000000\r\n"
            + "TZOFFSETFROM:+0100\r\nTZOFFSETTO:+0100\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\n"
            + "DTSTART;TZID=Private/Office:20260816T090000\r\nRRULE:FREQ=DAILY;COUNT=2\r\nEND:VEVENT\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\n"
            + "RECURRENCE-ID;TZID=Private/Office:20260817T090000\r\n"
            + "DTSTART;TZID=Private/Office:20260817T100000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Event);
        result.Projection.EntityUid.ShouldBe("u1");
        result.Diagnostics.ShouldBeEmpty();
        result.Properties.Count(property => property.Name == "UID").ShouldBe(2);
        result.Properties.Single(property => property.Name == "TZID").RawEncodedValue.ShouldBe("Private/Office");
    }

    [Theory]
    [InlineData("u2", "RRULE:FREQ=DAILY;COUNT=2", "recurrence_override_uid_mismatch")]
    public void Project_RejectsInvalidRecurrenceOverrideSet(string overrideUid, string recurrence, string diagnostic)
    {
        var content = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n{recurrence}\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nUID:{overrideUid}\r\nDTSTAMP:20260815T120000Z\r\nRECURRENCE-ID:20260817T090000Z\r\nDTSTART:20260817T100000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Diagnostics.Select(item => item.Code).ShouldBe([diagnostic]);
    }

    [Theory]
    [InlineData("BEGIN:VCALENDAR\r\nEND:VCALENDAR")]
    [InlineData("BEGIN:VTIMEZONE\r\nTZID:Nested\r\nEND:VTIMEZONE")]
    [InlineData("BEGIN:STANDARD\r\nDTSTART:19700101T000000\r\nTZOFFSETFROM:+0000\r\nTZOFFSETTO:+0000\r\nEND:STANDARD")]
    [InlineData("BEGIN:VALARM\r\nACTION:DISPLAY\r\nTRIGGER:-PT5M\r\nEND:VALARM")]
    public void Project_RejectsKnownComponentInIllegalTopology(string illegalComponent)
    {
        var content = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:X-SUPPORT\r\n{illegalComponent}\r\nEND:X-SUPPORT\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["known_component_topology_invalid"]);
    }

    [Fact]
    public void Project_RejectsInvalidValueTypeOnRegisteredProperty()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nRRULE;VALUE=X-BOGUS:FREQ=DAILY\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Properties.Single(property => property.Name == "RRULE").RawEncodedValue.ShouldBe("FREQ=DAILY");
        result.Diagnostics.Select(item => item.Code).ShouldBe(["registered_property_value_invalid"]);
    }

    [Theory]
    [InlineData("RRULE;VALUE=TEXT:FREQ=DAILY")]
    [InlineData("URL;VALUE=TEXT:https://example.test/event")]
    [InlineData("DTSTAMP;VALUE=DATE:20260815")]
    public void Project_RejectsRecognizedButIncompatibleValueOverrides(string property)
    {
        var content = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n{property}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["registered_property_value_invalid"]);
    }

    [Fact]
    public void Project_PermitsLegitimateDateAlternate()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART;VALUE=DATE:20260816\r\nDTEND;VALUE=DATE:20260817\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Event);
        result.Properties.Single(property => property.Name == "DTSTART").ValueType.ShouldBe(CalendarPropertyValueType.Date);
    }

    [Theory]
    [InlineData("ORGANIZER;CN=Owner;X-KEEP=One,one:urn:uuid:organizer")]
    [InlineData("ATTENDEE:mailto:guest@example.test")]
    [InlineData("ATTENDEE:urn:uuid:attendee")]
    [InlineData("ATTENDEE;X-CUSTOM=a,b:urn:uuid:attendee")]
    [InlineData("ATTENDEE;CN=Guest;ROLE=REQ-PARTICIPANT;PARTSTAT=NEEDS-ACTION;RSVP=TRUE:urn:uuid:attendee")]
    [InlineData("ATTENDEE;CN=Guest;ROLE=REQ-PARTICIPANT;PARTSTAT=NEEDS-ACTION;RSVP=TRUE;X-CUSTOM=a,b:urn:uuid:attendee")]
    [InlineData("CONTACT:Desk\r\nRESOURCES:Room 1")]
    [InlineData("RELATED-TO;RELTYPE=PARENT:parent-uid")]
    [InlineData("REQUEST-STATUS:2.0;Success")]
    [InlineData("ATTACH;LABEL=Brief:https://files.example.test/a,b;c")]
    [InlineData("COMMENT:Preserve me")]
    [InlineData("BEGIN:VALARM\r\nACTION:DISPLAY\r\nTRIGGER;RELATED=END:-PT15M\r\nDESCRIPTION:Reminder\r\nEND:VALARM")]
    [InlineData("BEGIN:VALARM\r\nACTION:EMAIL\r\nTRIGGER:-PT30M\r\nSUMMARY:Subject\r\nDESCRIPTION:Body\r\nATTENDEE:mailto:recipient@example.test\r\nATTACH:https://files.example.test/agenda\r\nEND:VALARM")]
    public void Project_CorroboratesEachValidRichRegisteredForm(string probe)
    {
        var content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + probe + "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Event);
        result.Diagnostics.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("STRUCTURED-DATA;VALUE=URI:not a uri")]
    [InlineData("CONCEPT:not a uri")]
    [InlineData("IMAGE;VALUE=BINARY;ENCODING=BASE64:not-base64!")]
    [InlineData("IMAGE;VALUE=BINARY:aGVsbG8=")]
    [InlineData("IMAGE;VALUE=BINARY;ENCODING=8BIT:aGVsbG8=")]
    [InlineData("STRUCTURED-DATA;VALUE=BINARY;ENCODING=BASE64:not-base64!")]
    [InlineData("STRUCTURED-DATA;VALUE=BINARY:e30=")]
    [InlineData("STRUCTURED-DATA;VALUE=BINARY;ENCODING=BASE64;ENCODING=BASE64:e30=")]
    [InlineData("BEGIN:PARTICIPANT\r\nPARTICIPANT-TYPE:SPEAKER\r\nUID:p1\r\nUID:p2\r\nEND:PARTICIPANT")]
    [InlineData("BEGIN:PARTICIPANT\r\nPARTICIPANT-TYPE:NOT VALID\r\nUID:p1\r\nEND:PARTICIPANT")]
    [InlineData("BEGIN:VLOCATION\r\nNAME:missing uid\r\nEND:VLOCATION")]
    public void Project_KeepsMalformedRichExtensionsOpaque(string probe)
    {
        var content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + probe + "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("CALENDAR-ADDRESS:urn:uuid:speaker")]
    [InlineData("PARTICIPANT-TYPE:SPEAKER")]
    [InlineData("CONFERENCE:https://example.test/conference")]
    [InlineData("IMAGE:https://example.test/image")]
    [InlineData("STRUCTURED-DATA;VALUE=URI:https://example.test/data")]
    public void Project_RejectsRemovedExtensionPropertiesOnUnsupportedComponentPaths(string property)
    {
        var content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + "BEGIN:VALARM\r\nACTION:DISPLAY\r\nTRIGGER:-PT5M\r\nDESCRIPTION:Reminder\r\n"
            + property + "\r\nEND:VALARM\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("CONCEPT:https://example.test/concept")]
    [InlineData("CONFERENCE:https://example.test/conference")]
    [InlineData("IMAGE:https://example.test/image")]
    [InlineData("LINK:https://example.test/link")]
    [InlineData("STRUCTURED-DATA;VALUE=URI:https://example.test/data")]
    [InlineData("STYLED-DESCRIPTION;FMTTYPE=text/html:<b>valid</b>")]
    public void Project_ValidatesEachRemovedEntityExtensionBeforeProjecting(string property)
    {
        var content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + property + "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Event);
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public void ProjectParsedAuthority_PreservesFilteredExtensionAndPeriodRecurrenceFidelity()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VTODO\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + "RDATE;VALUE=PERIOD:20260817T090000Z/PT1H\r\n"
            + "CONFERENCE:https://example.test/conference\r\nEND:VTODO\r\nEND:VCALENDAR\r\n";
        var document = CalendarContentDocument.Parse(Encoding.UTF8.GetBytes(content));

        var result = CalendarResourceProjector.Project(
            document,
            CalendarResourceProjector.LoadTypedCalendar(document));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Todo);
        result.Diagnostics.ShouldBeEmpty();
        result.Properties.ShouldContain(property => property.Name == "CONFERENCE");
        result.Properties.ShouldContain(property => property.Name == "RDATE");
    }

    [Theory]
    [InlineData("ATTACH;VALUE=BINARY;ENCODING=BASE64:aGVsbG8=")]
    [InlineData("IMAGE;VALUE=BINARY;ENCODING=BASE64;FMTTYPE=image/png:aGVsbG8=")]
    [InlineData("LINK;VALUE=UID;LINKREL=alternate:linked-uid")]
    [InlineData("LINK;VALUE=XML-REFERENCE;LINKREL=alternate:https://example.test/data.xml#item")]
    [InlineData("STRUCTURED-DATA;VALUE=TEXT;FMTTYPE=application/json;SCHEMA=\"https://example.test/schema\":e30=")]
    [InlineData("STRUCTURED-DATA;VALUE=BINARY;ENCODING=BASE64;FMTTYPE=application/json;SCHEMA=\"https://example.test/schema\":e30=")]
    public void Project_ValidStandardsGrammarOutsideTypedSurfaceIsOpaqueButExactValid(string property)
    {
        var content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + property + "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var bytes = Encoding.UTF8.GetBytes(content);
        var document = CalendarContentDocument.Parse(bytes);

        CalendarResourceProjector.IsValidExactResource(document).ShouldBeTrue();
        var result = CalendarResourceProjector.Project(bytes);

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["typed_projection_unsupported"]);
    }

    [Theory]
    [MemberData(nameof(OrderedCreateCollections))]
    public void CreateFidelityRejectsReorderedNamedCollectionsAndComponents(
        string submittedProbe,
        string observedProbe)
    {
        static byte[] Resource(string probe) => Encoding.UTF8.GetBytes(
            "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\n"
            + "BEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + probe + "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");

        CalendarEntityCreateFidelity.IsEquivalent(Resource(submittedProbe), Resource(observedProbe)).ShouldBeFalse();
    }

    [Fact]
    public void CreateFidelityNormalizesParameterOrderTokenCaseAndDefaultValue()
    {
        var submitted = Encoding.UTF8.GetBytes(
            "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\n"
            + "UID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + "ATTENDEE;VALUE=CAL-ADDRESS;ROLE=REQ-PARTICIPANT;X-A=one:mailto:a@example.test\r\n"
            + "END:VEVENT\r\nEND:VCALENDAR\r\n");
        var observed = Encoding.UTF8.GetBytes(
            "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\n"
            + "UID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
            + "attendee;X-A=one;ROLE=req-participant:mailto:a@example.test\r\n"
            + "END:VEVENT\r\nEND:VCALENDAR\r\n");

        CalendarEntityCreateFidelity.IsEquivalent(submitted, observed).ShouldBeTrue();
    }

    [Fact]
    public void CreateFidelityTreatsZeroRelativeTriggerWithSameRelationAsEquivalent()
    {
        var submitted = TodoWithAlarmTrigger("TRIGGER;RELATED=END:-PT0M");
        var observed = TodoWithAlarmTrigger("TRIGGER;RELATED=END:PT0S");

        CalendarEntityCreateFidelity.IsEquivalent(submitted, observed).ShouldBeTrue();
        CalendarEntityCreateFidelity.IsPatchEquivalent(submitted, observed).ShouldBeTrue();
        CalendarEntityCreateFidelity.IsExactEquivalent(submitted, observed).ShouldBeTrue();
    }

    [Theory]
    [InlineData("TRIGGER;RELATED=END:-PT0M", "TRIGGER:PT0S")]
    [InlineData("TRIGGER;RELATED=END:-PT0M", "TRIGGER;RELATED=START:PT0S")]
    [InlineData("TRIGGER;RELATED=END:-PT0M", "TRIGGER;RELATED=END:PT1S")]
    [InlineData("TRIGGER;RELATED=END:-PT5M", "TRIGGER;RELATED=END:PT5M")]
    public void CreateFidelityKeepsDistinctRelativeTriggerSemantics(
        string submittedTrigger,
        string observedTrigger)
    {
        CalendarEntityCreateFidelity.IsEquivalent(
            TodoWithAlarmTrigger(submittedTrigger),
            TodoWithAlarmTrigger(observedTrigger)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("DURATION:PT60M", "DURATION:PT1H")]
    [InlineData("DURATION:P1W", "DURATION:P7D")]
    public void CreateFidelityTreatsEquivalentDurationValuesAsEqual(string submittedProbe, string observedProbe)
    {
        CalendarEntityCreateFidelity.IsEquivalent(
            TimedEventWithProbe(submittedProbe),
            TimedEventWithProbe(observedProbe)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("DURATION:P1D", "DURATION:PT24H")]
    [InlineData("DURATION:PT1H", "DURATION:PT2H")]
    [InlineData("DURATION:PT60M", "DURATION:PT60S")]
    public void CreateFidelityKeepsDistinctDurationSemantics(string submittedProbe, string observedProbe)
    {
        CalendarEntityCreateFidelity.IsEquivalent(
            TimedEventWithProbe(submittedProbe),
            TimedEventWithProbe(observedProbe)).ShouldBeFalse();
    }

    private static byte[] TodoWithAlarmTrigger(string triggerLine) => Encoding.UTF8.GetBytes(
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VTODO\r\n"
        + "UID:u1\r\nDTSTAMP:20260815T120000Z\r\n"
        + "DUE;TZID=America/Sao_Paulo:20261218T110000\r\nSUMMARY:Reminder\r\n"
        + "BEGIN:VALARM\r\nACTION:DISPLAY\r\nDESCRIPTION:Reminder\r\n"
        + triggerLine + "\r\nEND:VALARM\r\nEND:VTODO\r\nEND:VCALENDAR\r\n");

    private static byte[] TimedEventWithProbe(string probe) => Encoding.UTF8.GetBytes(
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\n"
        + "UID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n"
        + probe + "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");

    public static IEnumerable<object[]> OrderedCreateCollections()
    {
        yield return ["COMMENT:first\r\nCOMMENT:second", "COMMENT:second\r\nCOMMENT:first"];
        yield return
        [
            "ATTENDEE:mailto:first@example.test\r\nATTENDEE:mailto:second@example.test",
            "ATTENDEE:mailto:second@example.test\r\nATTENDEE:mailto:first@example.test"
        ];
        yield return
        [
            Participant("first") + "\r\n" + Participant("second"),
            Participant("second") + "\r\n" + Participant("first")
        ];
        yield return
        [
            Location("first") + "\r\n" + Location("second"),
            Location("second") + "\r\n" + Location("first")
        ];
        yield return
        [
            Alarm("first") + "\r\n" + Alarm("second"),
            Alarm("second") + "\r\n" + Alarm("first")
        ];

        static string Participant(string uid) =>
            $"BEGIN:PARTICIPANT\r\nPARTICIPANT-TYPE:SPEAKER\r\nUID:{uid}\r\nEND:PARTICIPANT";
        static string Location(string uid) => $"BEGIN:VLOCATION\r\nUID:{uid}\r\nEND:VLOCATION";
        static string Alarm(string description) =>
            $"BEGIN:VALARM\r\nACTION:DISPLAY\r\nTRIGGER:-PT15M\r\nDESCRIPTION:{description}\r\nEND:VALARM";
    }

    [Theory]
    [InlineData("BEGIN:VALARM\r\nACTION:DISPLAY\r\nDESCRIPTION:alarm\r\nTRIGGER:NOT-A-DURATION\r\nEND:VALARM")]
    [InlineData("URL:not a uri")]
    [InlineData("ATTACH;ENCODING=BASE64;VALUE=BINARY:not-base64!")]
    [InlineData("ATTENDEE:not a uri")]
    public void Project_RejectsRegisteredPropertyDroppedByIcalNet(string probe)
    {
        var content = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n{probe}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["typed_projection_invalid"]);
    }

    [Fact]
    public void Project_RejectsMissingRequiredCalendarProperty()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Diagnostics.Select(item => item.Code).ShouldBe(["calendar_required_property_invalid"]);
    }

    [Fact]
    public void Project_RejectsEntityWithoutDtstamp()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTART:20260816T090000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Diagnostics.Select(item => item.Code).ShouldBe(["entity_dtstamp_invalid"]);
    }

    [Theory]
    [InlineData("VEVENT", "DTEND:20260816T100000Z")]
    [InlineData("VTODO", "DUE:20260816T100000Z")]
    public void Project_RejectsMutuallyExclusiveEndAndDuration(string component, string endProperty)
    {
        var content = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:{component}\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n{endProperty}\r\nDURATION:PT1H\r\nEND:{component}\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Diagnostics.Select(item => item.Code).ShouldBe(["entity_temporal_cardinality"]);
    }

    [Theory]
    [InlineData("VEVENT", "CREATED:20260815T100000Z")]
    [InlineData("VEVENT", "LAST-MODIFIED:20260815T110000Z")]
    [InlineData("VEVENT", "GEO:37.386013;-122.082932")]
    [InlineData("VEVENT", "ORGANIZER:mailto:organizer@example.test")]
    [InlineData("VTODO", "PERCENT-COMPLETE:50")]
    [InlineData("VEVENT", "SEQUENCE:1")]
    public void Project_RejectsRepeatedRegisteredEntitySingletons(string component, string property)
    {
        var content = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:{component}\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\n{property}\r\n{property}\r\nEND:{component}\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["singleton_property_repeated"]);
    }

    [Theory]
    [InlineData("+0000")]
    [InlineData("-0400")]
    [InlineData("+053045")]
    [InlineData("-053045")]
    public void Project_PreservesValidUtcOffsetsAsUnknownFrozenValues(string offset)
    {
        var content = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VTIMEZONE\r\nTZID:Custom\r\nBEGIN:STANDARD\r\nDTSTART:19700101T000000\r\nTZOFFSETFROM:{offset}\r\nTZOFFSETTO:+0000\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART;TZID=Custom:20260816T090000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Event);
        result.Properties.Single(property => property.Name == "TZOFFSETFROM").ValueType.ShouldBe(CalendarPropertyValueType.Unknown);
    }

    [Theory]
    [InlineData("-0000")]
    [InlineData("-000000")]
    [InlineData("+2400")]
    [InlineData("+0061")]
    [InlineData("+010061")]
    public void Project_RejectsInvalidUtcOffsets(string offset)
    {
        var content = $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VTIMEZONE\r\nTZID:Custom\r\nBEGIN:STANDARD\r\nDTSTART:19700101T000000\r\nTZOFFSETFROM:{offset}\r\nTZOFFSETTO:+0000\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART;TZID=Custom:20260816T090000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["registered_property_value_invalid"]);
    }

    [Fact]
    public void Project_RejectsUtcOffsetDeclaredAsFrozenTextValue()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VTIMEZONE\r\nTZID:Custom\r\nBEGIN:STANDARD\r\nDTSTART:19700101T000000\r\nTZOFFSETFROM;VALUE=TEXT:+0100\r\nTZOFFSETTO:+0000\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART;TZID=Custom:20260816T090000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["registered_property_value_invalid"]);
    }

    [Fact]
    public void Project_RejectsSemanticallyDuplicateRecurrenceIdentities()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VTIMEZONE\r\nTZID:America/New_York\r\nEND:VTIMEZONE\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART;TZID=America/New_York:20260816T090000\r\nRRULE:FREQ=DAILY;COUNT=3\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nRECURRENCE-ID;TZID=America/New_York:20260817T090000\r\nDTSTART;TZID=America/New_York:20260817T100000\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nRECURRENCE-ID;TZID=\"America/New_York\":20260817T090000\r\nDTSTART;TZID=America/New_York:20260817T110000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["recurrence_identity_duplicate"]);
    }

    [Fact]
    public void Project_RejectsRecurrenceIdentityWithDifferentTemporalFamily()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART;VALUE=DATE:20260816\r\nRRULE:FREQ=DAILY;COUNT=2\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nRECURRENCE-ID:20260817T090000Z\r\nDTSTART:20260817T100000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["recurrence_identity_family_mismatch"]);
    }

    [Fact]
    public void Project_PreservesLosslessPropertiesWhenTypedParsingFails()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART:20260816T090000Z\r\nRRULE:not-a-rule\r\nX-KEEP:still readable\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Properties.Single(property => property.Name == "X-KEEP").RawEncodedValue.ShouldBe("still readable");
        result.Diagnostics.Select(item => item.Code).ShouldBe(["typed_projection_invalid"]);
    }

    [Fact]
    public void Project_RejectsAmbiguousTemporalParametersWithoutThrowing()
    {
        const string content = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Example//EN\r\nBEGIN:VEVENT\r\nUID:u1\r\nDTSTAMP:20260815T120000Z\r\nDTSTART;TZID=A;TZID=B:20260816T090000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = CalendarResourceProjector.Project(Encoding.UTF8.GetBytes(content));

        result.Projection.Kind.ShouldBe(CalendarResourceProjectionKind.Opaque);
        result.Diagnostics.Select(item => item.Code).ShouldBe(["property_parameter_cardinality"]);
    }
}
