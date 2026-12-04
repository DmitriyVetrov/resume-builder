using System.Text.Json;
using System.Text.Json.Nodes;
using ResumeBuilder.Domain.Resumes;
using Xunit;
using static ResumeBuilder.Mcp.Tests.Ast;

namespace ResumeBuilder.Mcp.Tests;

/// <summary>DOC-01…DOC-30 (test-plan.md): each write tool as a pure function, the rebase rule and the read projections.</summary>
public sealed class DocumentOperationsTests
{
  private const string Summary = "00000000-0000-7000-8000-000000000001";
  private const string Experience = "00000000-0000-7000-8000-000000000002";
  private const string JobA = "00000000-0000-7000-8000-000000000003";
  private const string JobB = "00000000-0000-7000-8000-000000000004";
  private const string Skills = "00000000-0000-7000-8000-000000000005";
  private const string Languages = "00000000-0000-7000-8000-000000000006";
  private const string Email = "00000000-0000-7000-8000-000000000007";
  private const string Phone = "00000000-0000-7000-8000-000000000008";

  private static readonly McpTemplates Templates = McpTemplates.Load();

  private static Func<Guid> Ids()
  {
    var next = 0x100;
    return () => Guid.Parse($"00000000-0000-7000-8000-{next++:x12}");
  }

  private static JsonElement Args(string json) => JsonDocument.Parse(json).RootElement.Clone();

  private static ResumeEntry Entry(string id, string title, int year) =>
    new(id, title, "Example Systems", "Springfield", new PartialDate(year, 1), new PresentDate(), "", Blocks(P(T("Built things."))), false);

  internal static ResumeDocument Sample() => new(
    "Alex Sample", "T1", 0, "en", "MonthYearLong",
    new LayoutSettings("M", 10, 10, 1, "A4", new PageMargins(23, 23, 23, 23), null),
    new ResumeHeader("Alex Sample", "Platform Engineer", true, [new ContactItem(Email, "alex@example.com", null, "email"), new ContactItem(Phone, "+34 600 000 000", null, "phone")]),
    [
      new TextSection(Summary, "Summary", false, null, null, Blocks(P(T("Builds "), T("reliable", b: true), T(" systems.")))),
      new EntriesSection(Experience, "Experience", false, null, null, null, [Entry(JobA, "Engineer", 2020), Entry(JobB, "Intern", 2018)]),
      new ListSection(Skills, "Skills", false, null, "sidebar", [new ResumeListItem("00000000-0000-7000-8000-0000000000a1", [T("C#")]), new ResumeListItem("00000000-0000-7000-8000-0000000000a2", [T("Go")])]),
      new InlineSection(Languages, "Languages", false, null, null, P(T("English, Spanish"))),
    ]);

  private static string Doc(ResumeDocument document) => DocumentJson.Of(document);

  private static DocumentChange Apply(string tool, string args, ResumeDocument? document = null) =>
    DocumentOperations.Apply(tool, document ?? Sample(), Args(args), Ids());

  private static ToolError Fails(string tool, string args, ResumeDocument? document = null) =>
    Assert.Throws<ToolException>(() => Apply(tool, args, document)).Error;

  private static T Section<T>(ResumeDocument document, string id) where T : ResumeSection => Assert.IsType<T>(document.Sections.Single(s => s.Id == id));

  // ---------------------------------------------------------------- create

  [Fact]
  public void DOC01CreateTakesTheTemplateDefaultsAndMakesEveryId()
  {
    var change = DocumentOperations.Create(Args("""
      { "title": "Alex — Engineer", "templateId": "T4", "language": "es",
        "header": { "fullName": "Alex Sample", "headline": "Engineer", "contacts": [{ "kind": "email", "text": "alex@example.com" }] },
        "sections": [
          { "type": "text", "title": "Perfil", "text": "Hola **mundo**" },
          { "type": "entries", "title": "Experiencia", "entries": [{ "title": "Engineer", "start": { "year": 2020, "month": 3 }, "end": "present" }] },
          { "type": "list", "title": "Skills", "items": ["C#", "Go"] },
          { "type": "inline", "title": "Idiomas", "text": "Español" } ] }
      """), Templates, Ids());
    var d = change.Document;
    Assert.Equal(("Alex — Engineer", "T4", 0, "es", "MonthYearLong"), (d.Title, d.TemplateId, d.AccentPreset, d.Language, d.DateFormat));
    Assert.Equal(new LayoutSettings("M", 4, 6, 1, "A4", new PageMargins(23, 23, 23, 23), null), d.Layout with { Margins = d.Layout.Margins });
    Assert.Equal(new PageMargins(23, 23, 23, 23), d.Layout.Margins);
    Assert.True(d.Header.ShowPhoto);
    Assert.Equal(4, d.Sections.Count);
    var ids = new List<string> { d.Header.Contacts[0].Id };
    ids.AddRange(d.Sections.Select(s => s.Id));
    ids.AddRange(((EntriesSection)d.Sections[1]).Entries.Select(e => e.Id));
    ids.AddRange(((ListSection)d.Sections[2]).Items.Select(i => i.Id));
    Assert.All(ids, id => Assert.True(Guid.TryParse(id, out _)));
    Assert.Equal(ids.Count, ids.Distinct().Count());
    Assert.Equal(["contact", "section", "section", "entry", "section", "item", "item", "section"], change.Created.Select(c => c.Kind));
    Assert.Equal(Ast.Json(Blocks(P(T("Hola "), T("mundo", b: true)))), Ast.Json(((TextSection)d.Sections[0]).Body));
    Assert.Null(DocumentOperations.Validate(d));
  }

  [Fact]
  public void DOC01CreateAccentAndDateFormatWhenGiven()
  {
    var d = DocumentOperations.Create(Args("""{ "title": "x", "templateId": "T2", "accentPreset": 2, "language": "en", "dateFormat": "YearOnly", "header": { "fullName": "A" }, "sections": [] }"""), Templates, Ids()).Document;
    Assert.Equal((2, "YearOnly", 6, 6), (d.AccentPreset, d.DateFormat, d.Layout.SectionSpacing, d.Layout.EntrySpacing));
  }

  [Fact]
  public void DOC02CreateFillsSectionAndEntryDefaults()
  {
    var d = DocumentOperations.Create(Args("""{ "title": "x", "templateId": "T1", "language": "en", "header": { "fullName": "A" }, "sections": [{ "type": "entries", "title": "Education", "entries": [{ "title": "BSc" }] }] }"""), Templates, Ids()).Document;
    var section = Assert.IsType<EntriesSection>(Assert.Single(d.Sections));
    Assert.Equal((false, (int?)null, (string?)null, (EntryLabels?)null), (section.Hidden, section.ListColumns, section.Placement, section.Labels));
    var entry = Assert.Single(section.Entries);
    Assert.Equal(("BSc", "", "", "", false), (entry.Title, entry.Organization, entry.Location, entry.DateText, entry.PageBreakBefore));
    Assert.Null(entry.Start);
    Assert.Null(entry.End);
    Assert.Empty(entry.Description);
    Assert.Equal("", d.Header.Headline);
    Assert.Empty(d.Header.Contacts);
  }

  // ---------------------------------------------------------------- header and contacts

  [Fact]
  public void DOC03UpdateHeaderChangesOnlyTheGivenFields()
  {
    var change = Apply("update_header", """{ "headline": "Staff Engineer" }""");
    Assert.Equal(Doc(Sample() with { Header = Sample().Header with { Headline = "Staff Engineer" } }), Doc(change.Document));
    Assert.Equal(["header.headline"], change.Targets);
    Assert.False(Apply("update_header", """{ "showPhoto": false }""").Document.Header.ShowPhoto);
  }

  [Fact]
  public void DOC04SetContactsOrdersKeepsIdsAndMakesNewOnes()
  {
    var change = Apply("set_contacts", $$"""{ "contacts": [{ "contactId": "{{Phone}}", "kind": "phone", "text": "+34 611" }, { "kind": "link", "text": "example.com", "url": "https://example.com" }] }""");
    var contacts = change.Document.Header.Contacts;
    Assert.Equal(2, contacts.Count);
    Assert.Equal((Phone, "+34 611", "phone"), (contacts[0].Id, contacts[0].Text, contacts[0].Kind));
    Assert.NotEqual(Email, contacts[1].Id);
    Assert.Equal("https://example.com", contacts[1].Url);
    Assert.Equal("contact", Assert.Single(change.Created).Kind);
    Assert.Equal("not_found", Fails("set_contacts", """{ "contacts": [{ "contactId": "00000000-0000-7000-8000-00000000ffff", "kind": "email", "text": "x" }] }""").Code);
  }

  // ---------------------------------------------------------------- sections

  public static TheoryData<string, Type> SectionTypes() => new()
  {
    { """{ "type": "text", "title": "About", "text": "One.\n\n- two" }""", typeof(TextSection) },
    { """{ "type": "inline", "title": "Interests", "text": "Chess, **running**" }""", typeof(InlineSection) },
    { """{ "type": "list", "title": "Tools", "items": ["Git", "Docker"] }""", typeof(ListSection) },
    { """{ "type": "entries", "title": "Certificates", "labels": { "title": "Name", "organization": null, "location": null }, "entries": [{ "title": "CKA", "organization": "CNCF", "start": { "year": 2023, "month": null } }] }""", typeof(EntriesSection) },
  };

  [Theory]
  [MemberData(nameof(SectionTypes))]
  public void DOC05AddSectionOfEachType(string section, Type type)
  {
    var change = Apply("add_section", section);
    Assert.Equal(5, change.Document.Sections.Count);
    var added = change.Document.Sections[^1];
    Assert.IsType(type, added);
    Assert.Equal(added.Id, change.Created[0].Id);
    Assert.Null(DocumentOperations.Validate(change.Document));
  }

  [Theory]
  [InlineData(0, 0)]
  [InlineData(2, 2)]
  [InlineData(4, 4)]
  public void DOC05AddSectionAtAPosition(int position, int index)
  {
    var change = Apply("add_section", $$"""{ "type": "text", "title": "New", "text": "x", "position": {{position}} }""");
    Assert.Equal(5, change.Document.Sections.Count);
    Assert.Equal("New", change.Document.Sections[index].Title);
    Assert.Equal(["sections.order"], change.Targets);
  }

  [Theory]
  [InlineData("""{ "type": "text", "title": "x", "items": ["a"] }""", "items")]
  [InlineData("""{ "type": "list", "title": "x", "entries": [] }""", "entries")]
  [InlineData("""{ "type": "entries", "title": "x", "text": "a" }""", "text")]
  [InlineData("""{ "type": "inline", "title": "x", "labels": null }""", "labels")]
  public void DOC06ContentOfAnotherTypeIsAValidationError(string section, string field)
  {
    var error = Fails("add_section", section);
    Assert.Equal("validation", error.Code);
    Assert.Equal(field, error.Path);
  }

  [Fact]
  public void DOC07AnInlineSectionTakesOneParagraph()
  {
    var error = Fails("add_section", """{ "type": "inline", "title": "x", "text": "a\n\nb" }""");
    Assert.Equal(("validation", "text"), (error.Code, error.Path));
  }

  [Fact]
  public void DOC08UpdateSection()
  {
    var d = Apply("update_section", $$"""{ "sectionId": "{{Summary}}", "title": "Profile", "hidden": true, "placement": "main", "text": "New *text*" }""").Document;
    var s = Section<TextSection>(d, Summary);
    Assert.Equal(("Profile", true, "main"), (s.Title, s.Hidden, s.Placement));
    Assert.Equal(Ast.Json(Blocks(P(T("New "), T("text", i: true)))), Ast.Json(s.Body));
    var items = Section<ListSection>(Apply("update_section", $$"""{ "sectionId": "{{Skills}}", "items": ["Rust", "C#", "Go"] }""").Document, Skills).Items;
    Assert.Equal(["Rust", "C#", "Go"], items.Select(i => ((TextRun)i.Text[0]).Value));
    Assert.DoesNotContain(items, i => i.Id == "00000000-0000-7000-8000-0000000000a1");
    Assert.Equal("English", ((TextRun)Section<InlineSection>(Apply("update_section", $$"""{ "sectionId": "{{Languages}}", "text": "English" }""").Document, Languages).Body.Inlines[0]).Value);
    Assert.Equal([$"section:{Skills}"], Apply("update_section", $$"""{ "sectionId": "{{Skills}}", "hidden": true }""").Targets);
  }

  [Theory]
  [InlineData(Skills, "text")]
  [InlineData(Experience, "text")]
  [InlineData(Summary, "items")]
  [InlineData(Languages, "items")]
  public void DOC09UpdateSectionWithContentOfAnotherType(string sectionId, string field)
  {
    var value = field == "text" ? "\"x\"" : "[\"x\"]";
    var error = Fails("update_section", $$"""{ "sectionId": "{{sectionId}}", "{{field}}": {{value}} }""");
    Assert.Equal(("validation", field), (error.Code, error.Path));
  }

  [Fact]
  public void DOC10RemoveAndMoveSection()
  {
    var removed = Apply("remove_section", $$"""{ "sectionId": "{{Skills}}" }""");
    Assert.Equal([Summary, Experience, Languages], removed.Document.Sections.Select(s => s.Id));
    Assert.Equal(["sections.order", $"section:{Skills}"], removed.Targets);
    Assert.Equal([Skills, Summary, Experience, Languages], Apply("move_section", $$"""{ "sectionId": "{{Skills}}", "position": 0 }""").Document.Sections.Select(s => s.Id));
    Assert.Equal([Experience, Skills, Languages, Summary], Apply("move_section", $$"""{ "sectionId": "{{Summary}}", "position": 3 }""").Document.Sections.Select(s => s.Id));
    Assert.Equal(("validation", "position"), (Fails("move_section", $$"""{ "sectionId": "{{Summary}}", "position": 4 }""").Code, Fails("move_section", $$"""{ "sectionId": "{{Summary}}", "position": 4 }""").Path));
  }

  // ---------------------------------------------------------------- entries

  [Fact]
  public void DOC11EntryTools()
  {
    var added = Apply("add_entry", $$"""{ "sectionId": "{{Experience}}", "position": 0, "entry": { "title": "Lead", "organization": "Acme", "start": { "year": 2024, "month": 5 }, "end": "present", "description": "- Led\n- Shipped" } }""");
    var entries = Section<EntriesSection>(added.Document, Experience).Entries;
    Assert.Equal(["Lead", "Engineer", "Intern"], entries.Select(e => e.Title));
    Assert.Equal(new PartialDate(2024, 5), entries[0].Start);
    Assert.IsType<PresentDate>(entries[0].End);
    Assert.Equal(Ast.Json(Blocks(UL([T("Led")], [T("Shipped")]))), Ast.Json(entries[0].Description));
    Assert.Equal(new CreatedId("entry", entries[0].Id, Experience), Assert.Single(added.Created));
    Assert.Equal([$"section:{Experience}"], added.Targets);

    var updated = Section<EntriesSection>(Apply("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}", "title": "Senior Engineer", "end": { "year": 2025, "month": null } }""").Document, Experience).Entries[0];
    Assert.Equal(("Senior Engineer", "Example Systems"), (updated.Title, updated.Organization));
    Assert.Equal(new PartialDate(2025, null), updated.End);
    Assert.Null(Section<EntriesSection>(Apply("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}", "start": null }""").Document, Experience).Entries[0].Start);
    Assert.Equal([$"entry:{JobA}"], Apply("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}", "title": "x" }""").Targets);

    Assert.Equal([JobB], Section<EntriesSection>(Apply("remove_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}" }""").Document, Experience).Entries.Select(e => e.Id));
    Assert.Equal([JobB, JobA], Section<EntriesSection>(Apply("move_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}", "position": 1 }""").Document, Experience).Entries.Select(e => e.Id));
  }

  [Theory]
  [InlineData("add_entry", """ "entry": { "title": "x" } """)]
  [InlineData("replace_entries", """ "entries": [] """)]
  [InlineData("remove_entry", """ "entryId": "00000000-0000-7000-8000-000000000003" """)]
  public void DOC12EntryToolsNeedAnEntriesSection(string tool, string rest)
  {
    var error = Fails(tool, $$"""{ "sectionId": "{{Skills}}", {{rest}} }""");
    Assert.Equal(("validation", "sectionId"), (error.Code, error.Path));
  }

  [Fact]
  public void DOC13ReplaceEntries()
  {
    var change = Apply("replace_entries", $$"""{ "sectionId": "{{Experience}}", "entries": [{ "title": "One" }, { "title": "Two" }] }""");
    var section = Section<EntriesSection>(change.Document, Experience);
    Assert.Equal(["One", "Two"], section.Entries.Select(e => e.Title));
    Assert.DoesNotContain(section.Entries, e => e.Id is JobA or JobB);
    Assert.Equal(2, change.Created.Count);
  }

  [Theory]
  [InlineData("update_section", """ "sectionId": "00000000-0000-7000-8000-00000000ffff", "title": "x" """, "section")]
  [InlineData("remove_section", """ "sectionId": "00000000-0000-7000-8000-00000000ffff" """, "section")]
  [InlineData("update_entry", """ "sectionId": "00000000-0000-7000-8000-000000000002", "entryId": "00000000-0000-7000-8000-00000000ffff", "title": "x" """, "entry")]
  public void DOC14UnknownIdsAreNotFound(string tool, string args, string kind)
  {
    var error = Fails(tool, "{" + args + "}");
    Assert.Equal("not_found", error.Code);
    Assert.Contains(kind, error.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void DOC15Dates()
  {
    var error = Fails("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}", "start": "present" }""");
    Assert.Equal(("validation", "start"), (error.Code, error.Path));
    var entry = Section<EntriesSection>(Apply("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}", "start": { "year": 2019, "month": null }, "end": null, "dateText": "Summer" }""").Document, Experience).Entries[0];
    Assert.Equal((new PartialDate(2019, null), (EndDate?)null, "Summer"), (entry.Start, entry.End, entry.DateText));
  }

  // ---------------------------------------------------------------- limits

  [Fact]
  public void DOC16AFieldOverItsLimitNamesThePathTheLimitAndTheLength()
  {
    var d = Apply("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobB}}", "title": "{{new string('x', 163)}}" }""").Document;
    var error = DocumentOperations.Validate(d);
    Assert.NotNull(error);
    Assert.Equal(("validation", "sections[1].entries[1].title"), (error.Code, error.Path));
    Assert.Equal("sections[1].entries[1].title: at most 150 characters, got 163", error.Message);
    var header = DocumentOperations.Validate(Sample() with { Header = Sample().Header with { Headline = new string('h', 201) } });
    Assert.Equal("header.headline: at most 200 characters, got 201", header!.Message);
  }

  [Fact]
  public void DOC17CountsAndTheTotalTextLimit()
  {
    var many = Sample() with { Sections = [.. Enumerable.Range(0, 101).Select(i => (ResumeSection)new TextSection(Guid.CreateVersion7().ToString(), $"S{i}", false, null, null, []))] };
    var count = DocumentOperations.Validate(many);
    Assert.NotNull(count);
    Assert.Equal("sections", count.Path);
    var huge = Sample() with { Sections = [new TextSection(Summary, "S", false, null, null, Blocks(P(T(new string('a', 50_001)))))] };
    var error = DocumentOperations.Validate(huge);
    Assert.NotNull(error);
    Assert.Equal("validation", error.Code);
    Assert.Contains("50000", error.Message.Replace(",", "", StringComparison.Ordinal), StringComparison.Ordinal);
  }

  [Fact]
  public void DOC18AnInvertedDateRangeIsValid()
  {
    var d = Apply("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}", "start": { "year": 2025, "month": 1 }, "end": { "year": 2020, "month": 1 } }""").Document;
    Assert.Null(DocumentOperations.Validate(d));
    Assert.Equal(new PartialDate(2025, 1), Section<EntriesSection>(d, Experience).Entries[0].Start);
  }

  /// <summary>DOC-19 (review R1): an argument of the wrong JSON type is a validation error naming it, never a silent default.</summary>
  [Theory]
  [InlineData("update_header", """{ "fullName": 42 }""", "fullName")]
  [InlineData("update_header", """{ "headline": ["x"] }""", "headline")]
  [InlineData("update_header", """{ "showPhoto": "yes" }""", "showPhoto")]
  [InlineData("update_section", """{ "sectionId": "00000000-0000-7000-8000-000000000001", "title": { "x": 1 } }""", "title")]
  [InlineData("update_section", """{ "sectionId": "00000000-0000-7000-8000-000000000001", "hidden": 1 }""", "hidden")]
  [InlineData("update_section", """{ "sectionId": "00000000-0000-7000-8000-000000000005", "items": "C#" }""", "items")]
  [InlineData("update_section", """{ "sectionId": "00000000-0000-7000-8000-000000000005", "items": [1] }""", "items[0]")]
  [InlineData("update_entry", """{ "sectionId": "00000000-0000-7000-8000-000000000002", "entryId": "00000000-0000-7000-8000-000000000003", "organization": false }""", "organization")]
  [InlineData("update_entry", """{ "sectionId": "00000000-0000-7000-8000-000000000002", "entryId": "00000000-0000-7000-8000-000000000003", "start": { "year": "2020", "month": 1 } }""", "start.year")]
  [InlineData("update_entry", """{ "sectionId": "00000000-0000-7000-8000-000000000002", "entryId": "00000000-0000-7000-8000-000000000003", "end": { "year": 2020, "month": "May" } }""", "end.month")]
  [InlineData("set_contacts", """{ "contacts": [{ "kind": "email", "text": 7 }] }""", "contacts[0].text")]
  [InlineData("set_contacts", """{ "contacts": "x" }""", "contacts")]
  [InlineData("add_section", """{ "type": "text", "title": "x", "position": "1" }""", "position")]
  [InlineData("add_entry", """{ "sectionId": "00000000-0000-7000-8000-000000000002", "entry": "x" }""", "entry")]
  public void DOC19ArgumentsOfTheWrongTypeAreValidationErrors(string tool, string args, string path)
  {
    var error = Fails(tool, args);
    Assert.Equal(("validation", path), (error.Code, error.Path));
  }

  /// <summary>DOC-19 (review D1): explicit null on a field the schema does not make nullable is a validation error.</summary>
  [Theory]
  [InlineData("update_header", """{ "fullName": null }""", "fullName")]
  [InlineData("update_header", """{ "showPhoto": null }""", "showPhoto")]
  [InlineData("set_contacts", """{ "contacts": null }""", "contacts")]
  [InlineData("set_contacts", """{ "contacts": [{ "kind": "email", "text": null }] }""", "contacts[0].text")]
  [InlineData("update_section", """{ "sectionId": "00000000-0000-7000-8000-000000000001", "title": null }""", "title")]
  [InlineData("update_section", """{ "sectionId": "00000000-0000-7000-8000-000000000001", "text": null }""", "text")]
  [InlineData("update_section", """{ "sectionId": "00000000-0000-7000-8000-000000000005", "items": null }""", "items")]
  [InlineData("update_entry", """{ "sectionId": "00000000-0000-7000-8000-000000000002", "entryId": "00000000-0000-7000-8000-000000000003", "title": null }""", "title")]
  [InlineData("update_entry", """{ "sectionId": "00000000-0000-7000-8000-000000000002", "entryId": "00000000-0000-7000-8000-000000000003", "description": null }""", "description")]
  [InlineData("replace_entries", """{ "sectionId": "00000000-0000-7000-8000-000000000002", "entries": null }""", "entries")]
  [InlineData("add_section", """{ "type": "text", "title": "x", "position": null }""", "position")]
  public void DOC19NullOnANonNullableFieldIsAValidationError(string tool, string args, string path)
  {
    var error = Fails(tool, args);
    Assert.Equal(("validation", path), (error.Code, error.Path));
  }

  [Fact]
  public void DOC19NullWhereTheSchemaAllowsItClearsTheValue()
  {
    var section = Apply("update_section", $$"""{ "sectionId": "{{Skills}}", "placement": null }""").Document.Sections[2];
    Assert.Null(section.Placement);
    var contact = Apply("set_contacts", """{ "contacts": [{ "kind": "link", "text": "example.com", "url": null }] }""").Document.Header.Contacts[0];
    Assert.Null(contact.Url);
    var entry = Section<EntriesSection>(Apply("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}", "end": null, "start": { "year": 2020, "month": null } }""").Document, Experience).Entries[0];
    Assert.Equal((new PartialDate(2020, null), (EndDate?)null), (entry.Start, entry.End));
    var added = Apply("add_section", """{ "type": "entries", "title": "x", "labels": { "title": null, "organization": "Org", "location": null } }""").Document.Sections[^1];
    var labels = Assert.IsType<EntriesSection>(added).Labels;
    Assert.Equal(new EntryLabels(null, "Org", null), labels);
  }

  [Fact]
  public void DOC19CreateChecksTypesToo()
  {
    var error = Assert.Throws<ToolException>(() => DocumentOperations.Create(Args("""{ "title": "x", "templateId": "T1", "language": "en", "header": { "fullName": 42 }, "sections": [] }"""), Templates, Ids())).Error;
    Assert.Equal(("validation", "header.fullName"), (error.Code, error.Path));
    error = Assert.Throws<ToolException>(() => DocumentOperations.Create(Args("""{ "title": "x", "templateId": "T1", "language": "en", "header": { "fullName": "A" }, "sections": [{ "type": "entries", "title": "E", "entries": [{ "title": 5 }] }] }"""), Templates, Ids())).Error;
    Assert.Equal(("validation", "sections[0].entries[0].title"), (error.Code, error.Path));
  }

  // ---------------------------------------------------------------- rebase (DD-MCP-06, DD-MCP-29)

  private static ResumeDocument EditorChanged(string sectionId) => Sample() with
  {
    Sections = [.. Sample().Sections.Select(s => s.Id == sectionId ? s with { Title = s.Title + " (edited)" } : s)],
  };

  [Fact]
  public void DOC24AnUntouchedTargetRebases()
  {
    var baseline = Fingerprints.Of(Sample());
    var latest = EditorChanged(Summary);
    var change = DocumentOperations.Apply("update_section", latest, Args($$"""{ "sectionId": "{{Skills}}", "hidden": true }"""), Ids());
    Assert.True(Fingerprints.CanRebase(baseline, latest, change.Targets));
    Assert.Equal("Summary (edited)", change.Document.Sections[0].Title);
    Assert.True(change.Document.Sections[2].Hidden);
  }

  [Fact]
  public void DOC25ATouchedTargetConflicts()
  {
    var change = Apply("update_section", $$"""{ "sectionId": "{{Summary}}", "hidden": true }""", EditorChanged(Summary));
    Assert.Equal([$"section:{Summary}"], change.Targets);
    Assert.False(Fingerprints.CanRebase(Fingerprints.Of(Sample()), EditorChanged(Summary), change.Targets));
  }

  [Fact]
  public void DOC26TargetsPerKind()
  {
    var baseline = Fingerprints.Of(Sample());
    var headlineChanged = Sample() with { Header = Sample().Header with { Headline = "Other" } };
    Assert.True(Fingerprints.CanRebase(baseline, headlineChanged, Apply("update_header", """{ "fullName": "Alex B" }""").Targets));
    Assert.False(Fingerprints.CanRebase(baseline, headlineChanged, Apply("update_header", """{ "headline": "Mine" }""").Targets));

    var contactChanged = Sample() with { Header = Sample().Header with { Contacts = [Sample().Header.Contacts[0]] } };
    Assert.False(Fingerprints.CanRebase(baseline, contactChanged, Apply("set_contacts", """{ "contacts": [] }""").Targets));
    Assert.True(Fingerprints.CanRebase(baseline, contactChanged, Apply("update_header", """{ "fullName": "x" }""").Targets));

    var otherEntry = Sample() with { Sections = [.. Sample().Sections.Select(s => s is EntriesSection e ? e with { Entries = [e.Entries[0], e.Entries[1] with { Title = "Edited" }] } : s)] };
    Assert.True(Fingerprints.CanRebase(baseline, otherEntry, Apply("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobA}}", "title": "x" }""").Targets));
    Assert.False(Fingerprints.CanRebase(baseline, otherEntry, Apply("update_entry", $$"""{ "sectionId": "{{Experience}}", "entryId": "{{JobB}}", "title": "x" }""").Targets));

    var reordered = Sample() with { Sections = [.. Sample().Sections.Reverse()] };
    Assert.False(Fingerprints.CanRebase(baseline, reordered, Apply("move_section", $$"""{ "sectionId": "{{Summary}}", "position": 1 }""").Targets));
    Assert.True(Fingerprints.CanRebase(baseline, reordered, Apply("update_section", $$"""{ "sectionId": "{{Summary}}", "title": "x" }""").Targets));
  }

  [Fact]
  public void DOC27ARetriedAddEntryCannotRebase()
  {
    var baseline = Fingerprints.Of(Sample());
    var first = Apply("add_entry", $$"""{ "sectionId": "{{Experience}}", "entry": { "title": "Lead" } }""");
    var retry = DocumentOperations.Apply("add_entry", first.Document, Args($$"""{ "sectionId": "{{Experience}}", "entry": { "title": "Lead" } }"""), Ids());
    Assert.Equal([$"section:{Experience}"], retry.Targets);
    Assert.Equal(3, Section<EntriesSection>(first.Document, Experience).Entries.Count);
    Assert.False(Fingerprints.CanRebase(baseline, first.Document, retry.Targets));
  }

  [Fact]
  public void DOC28FingerprintsFollowTheirElementAndNeedABaseRecord()
  {
    var a = Fingerprints.Of(Sample());
    Assert.Contains("header.fullName", a.Keys);
    Assert.Contains("header.headline", a.Keys);
    Assert.Contains("header.showPhoto", a.Keys);
    Assert.Contains("header.contacts", a.Keys);
    Assert.Contains("sections.order", a.Keys);
    Assert.Contains($"section:{Experience}", a.Keys);
    Assert.Contains($"entry:{JobA}", a.Keys);
    var b = Fingerprints.Of(EditorChanged(Skills));
    Assert.Equal(a.Where(p => p.Key != $"section:{Skills}"), b.Where(p => p.Key != $"section:{Skills}"));
    Assert.NotEqual(a[$"section:{Skills}"], b[$"section:{Skills}"]);
    Assert.All(a.Values, v => Assert.Matches("^[0-9a-f]{64}$", v));
    Assert.False(Fingerprints.CanRebase(null, Sample(), [$"section:{Skills}"]));
  }

  // ---------------------------------------------------------------- projections

  [Fact]
  public void DOC29TheOutline()
  {
    var outline = Projections.Outline(7, Sample());
    Assert.Equal(["version", "title", "templateId", "accentPreset", "language", "header", "sections"], outline.Select(p => p.Key));
    Assert.Equal(7, outline["version"]!.GetValue<long>());
    Assert.Equal("T1", outline["templateId"]!.ToString());
    Assert.Equal("Platform Engineer", outline["header"]!["headline"]!.ToString());
    Assert.Equal(Email, outline["header"]!["contacts"]![0]!["contactId"]!.ToString());
    var sections = outline["sections"]!.AsArray();
    Assert.Equal([Summary, Experience, Skills, Languages], sections.Select(s => s!["sectionId"]!.ToString()));
    Assert.Equal("Builds **reliable** systems.", sections[0]!["summary"]!["preview"]!.ToString());
    var entry = sections[1]!["summary"]!["entries"]![0]!;
    Assert.Equal((JobA, "Engineer", 2020), (entry["entryId"]!.ToString(), entry["title"]!.ToString(), entry["start"]!["year"]!.GetValue<int>()));
    Assert.Equal("present", entry["end"]!.ToString());
    Assert.Equal(2, sections[2]!["summary"]!["itemCount"]!.GetValue<int>());
    Assert.Equal("sidebar", sections[2]!["placement"]!.ToString());
  }

  [Fact]
  public void DOC30GetSectionReturnsMarkdownThatRoundTrips()
  {
    var summary = Projections.Section(Sample().Sections[0]);
    Assert.Equal(["sectionId", "type", "title", "hidden", "placement", "listColumns", "text"], summary.Select(p => p.Key));
    Assert.Equal("Builds **reliable** systems.", summary["text"]!.ToString());
    Assert.Equal(Ast.Json(((TextSection)Sample().Sections[0]).Body), Ast.Json(McpMarkdown.ParseBlocks(summary["text"]!.ToString())));
    var experience = Projections.Section(Sample().Sections[1]);
    Assert.Equal("Built things.", experience["entries"]![0]!["description"]!.ToString());
    Assert.Equal("Example Systems", experience["entries"]![1]!["organization"]!.ToString());
    var skills = Projections.Section(Sample().Sections[2]);
    Assert.Equal("C#", skills["items"]![0]!["text"]!.ToString());
    Assert.Equal("00000000-0000-7000-8000-0000000000a1", skills["items"]![0]!["itemId"]!.ToString());
  }
}

/// <summary>Structural comparison of whole documents through the contract's own JSON writer.</summary>
internal static class DocumentJson
{
  public static string Of(ResumeDocument document) => ResumeBuilder.Application.Resumes.ResumeDocumentWriter.ToJson(document);
}
