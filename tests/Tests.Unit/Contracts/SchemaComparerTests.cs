using Levante.AuditMesh.Application.Contracts;
using Levante.AuditMesh.Application.Graph;
using Levante.AuditMesh.Application.Sources;
using Levante.AuditMesh.Domain;
using Levante.AuditMesh.Domain.Graph;
using Levante.AuditMesh.Infrastructure.Contracts;

namespace Levante.AuditMesh.Tests.Unit.Contracts;

/// <summary>Every pair is an earlier and a later version of the same contract.</summary>
public sealed class SchemaComparerTests
{
    private const string Order = """{ "type": "object", "required": ["id", "customer"], "properties": { "id": { "type": "integer", "format": "int32" }, "customer": { "type": "string" }, "note": { "type": "string" }, "state": { "enum": ["open", "paid"] } } }""";

    [Theory]
    // What the provider answers.
    [InlineData("", "", Compatibility.Unchanged)]
    [InlineData("\"note\"", "\"total\": { \"type\": \"number\" }, \"note\"", Compatibility.Compatible)]
    [InlineData("\"customer\": { \"type\": \"string\" }, ", "", Compatibility.Breaking)]
    [InlineData("\"note\": { \"type\": \"string\" }, ", "", Compatibility.Unknown)]
    [InlineData("\"customer\": { \"type\": \"string\" }", "\"customer\": { \"type\": [\"string\", \"null\"] }", Compatibility.Breaking)]
    [InlineData("\"customer\": { \"type\": \"string\" }", "\"customer\": { \"type\": \"string\", \"nullable\": true }", Compatibility.Breaking)]
    [InlineData("\"customer\": { \"type\": \"string\" }", "\"customer\": { \"oneOf\": [{ \"type\": \"string\" }, { \"type\": \"null\" }] }", Compatibility.Breaking)]
    [InlineData("\"customer\": { \"type\": \"string\" }", "\"customer\": { \"type\": \"integer\" }", Compatibility.Breaking)]
    [InlineData("[\"id\", \"customer\"]", "[\"id\"]", Compatibility.Breaking)]
    [InlineData("[\"id\", \"customer\"]", "[\"id\", \"customer\", \"note\"]", Compatibility.Compatible)]
    [InlineData("int32", "int64", Compatibility.Unknown)]
    [InlineData("\"paid\"", "\"paid\", \"sent\"", Compatibility.Unknown)]
    [InlineData("\"open\", ", "", Compatibility.Compatible)]
    [InlineData("\"note\": { ", "\"note\": { \"maxLength\": 10, ", Compatibility.Unknown)]
    [InlineData("\"note\": { ", "\"note\": { \"not\": {}, ", Compatibility.Unknown)]
    public void Should_Protect_The_Reader_When_An_Answer_Changes(string old, string next, Compatibility expected) =>
        Assert.Equal(expected, OpenApi(Response(Order), Response(Replace(Order, old, next))).Result);

    [Theory]
    // What the consumer sends. The same change means the opposite.
    [InlineData("\"note\"", "\"total\": { \"type\": \"number\" }, \"note\"", Compatibility.Compatible)]
    [InlineData("\"customer\": { \"type\": \"string\" }, ", "", Compatibility.Unknown)]
    [InlineData("\"customer\": { \"type\": \"string\" }", "\"customer\": { \"type\": [\"string\", \"null\"] }", Compatibility.Compatible)]
    [InlineData("[\"id\", \"customer\"]", "[\"id\"]", Compatibility.Compatible)]
    [InlineData("[\"id\", \"customer\"]", "[\"id\", \"customer\", \"note\"]", Compatibility.Breaking)]
    [InlineData("\"paid\"", "\"paid\", \"sent\"", Compatibility.Compatible)]
    [InlineData("\"open\", ", "", Compatibility.Breaking)]
    public void Should_Protect_The_Writer_When_A_Request_Changes(string old, string next, Compatibility expected) =>
        Assert.Equal(expected, OpenApi(Request(Order), Request(Replace(Order, old, next))).Result);

    [Theory]
    [InlineData("""{ "parameters": [] }""", """{ "parameters": [{ "name": "limit", "in": "query", "schema": { "type": "integer" } }] }""", Compatibility.Compatible)]
    [InlineData("""{ "parameters": [] }""", """{ "parameters": [{ "name": "limit", "in": "query", "required": true, "schema": { "type": "integer" } }] }""", Compatibility.Breaking)]
    [InlineData("""{ "parameters": [{ "name": "id", "in": "path", "schema": { "type": "string" } }] }""", """{ "parameters": [{ "name": "id", "in": "path", "schema": { "type": "integer" } }] }""", Compatibility.Breaking)]
    [InlineData("""{ "responses": { "200": {} } }""", """{ "responses": { "200": {}, "404": {} } }""", Compatibility.Compatible)]
    [InlineData("""{ "responses": { "200": {}, "404": {} } }""", """{ "responses": { "200": {} } }""", Compatibility.Compatible)]
    [InlineData("""{ "responses": { "200": {} } }""", """{ "responses": { "202": {} } }""", Compatibility.Breaking)]
    [InlineData("""{ "responses": {} }""", """{ "responses": {}, "security": [{ "token": [] }] }""", Compatibility.Breaking)]
    [InlineData("""{ "responses": { "200": { "$ref": "other.json#/a" } } }""", """{ "responses": { "200": { "$ref": "other.json#/a" } }, "deprecated": true }""", Compatibility.Unknown)]
    public void Should_Compare_The_Whole_Operation_When_More_Than_A_Body_Changes(string before, string after, Compatibility expected) =>
        Assert.Equal(expected, OpenApi(before, after).Result);

    [Fact]
    public void Should_Name_Only_The_Outer_Change_When_A_Whole_Object_Comes_Or_Goes()
    {
        const string address = "\"note\": { \"type\": \"object\", \"required\": [\"city\"], \"properties\": { \"city\": { \"type\": \"string\" } } }";

        // The city is required only within an address that nobody has to send.
        var comparison = OpenApi(Request(Replace(Order, "\"note\": { \"type\": \"string\" }, ", "")), Request(Replace(Order, "\"note\": { \"type\": \"string\" }", address)));

        Assert.Equal((Compatibility.Compatible, "body.note"), (comparison.Result, Assert.Single(comparison.Changes).Element));
    }

    [Fact]
    public void Should_Not_Call_A_File_Unchanged_When_It_Refers_To_Another_One()
    {
        const string operation = """{ "responses": { "200": { "content": { "application/json": { "schema": { "$ref": "common.json#/Order" } } } } } }""";

        var comparison = OpenApi(operation, operation);

        Assert.Equal(Compatibility.Unknown, comparison.Result);
        Assert.Contains("common.json", Assert.Single(comparison.NotCompared));
    }

    [Fact]
    public void Should_End_When_A_Schema_Contains_Itself()
    {
        const string node = """{ "$ref": "#/components/schemas/Node" }""";
        const string components = """, "components": { "schemas": { "Node": { "properties": { "name": { "type": "string" }, "children": { "type": "array", "items": { "$ref": "#/components/schemas/Node" } } } } } }""";

        var comparison = OpenApi(Response(node), Response(node), components, components.Replace("\"name\": { \"type\": \"string\" }, ", "", StringComparison.Ordinal));

        Assert.Equal("response 200 body.name", Assert.Single(comparison.Changes).Element);
    }

    [Fact]
    public void Should_Stay_Small_When_A_Schema_Describes_A_Huge_Tree()
    {
        // Every level has ten references to the next one.
        var levels = string.Join(", ", Enumerable.Range(0, 12).Select(static level =>
            $$"""
              "L{{level}}": { "properties": { {{string.Join(", ", Enumerable.Range(0, 10).Select(item => $$"""
              "p{{item}}": { "$ref": "#/components/schemas/L{{level + 1}}" }
              """))}} } }
              """));
        var components = $$""", "components": { "schemas": { {{levels}}, "L12": {} } }""";

        var comparison = OpenApi(Response("""{ "$ref": "#/components/schemas/L0" }"""), Response("""{ "$ref": "#/components/schemas/L0" }"""), components, components + " ");

        Assert.Equal(Compatibility.Unknown, comparison.Result);
        Assert.Contains("too large", Assert.Single(comparison.NotCompared));
    }

    [Theory]
    [InlineData("", "", Compatibility.Unchanged)]
    [InlineData("string note = 3;", "string note = 3; int32 total = 4;", Compatibility.Compatible)]
    [InlineData("string note = 3;", "reserved 3;", Compatibility.Breaking)]
    [InlineData("string note = 3;", "int32 note = 3;", Compatibility.Breaking)]
    [InlineData("string note = 3;", "bytes note = 3;", Compatibility.Unknown)]
    [InlineData("string note = 3;", "string remark = 3;", Compatibility.Unknown)]
    [InlineData("string note = 3;", "string note = 4;", Compatibility.Breaking)]
    [InlineData("string note = 3;", "repeated string note = 3;", Compatibility.Breaking)]
    [InlineData("PAID = 1;", "PAID = 1; SENT = 2;", Compatibility.Unknown)]
    [InlineData("rpc Get (GetOrder) returns (Order);", "", Compatibility.Breaking)]
    [InlineData("returns (Order)", "returns (stream Order)", Compatibility.Breaking)]
    [InlineData("rpc Get", "rpc List (GetOrder) returns (stream Order) {} rpc Get", Compatibility.Compatible)]
    [InlineData("int32 id = 1;", "", Compatibility.Unknown)]
    [InlineData("int32 id = 1;", "int32 id = 1; string tenant = 2;", Compatibility.Compatible)]
    public void Should_Compare_Numbers_And_Types_When_A_Service_Changes(string old, string next, Compatibility expected)
    {
        const string proto = """
            syntax = "proto3"; // a comment; { "
            package shop.orders.v1;
            option csharp_namespace = "Shop.Orders";
            import "google/protobuf/timestamp.proto";
            /* service Old { } */
            service Orders { rpc Get (GetOrder) returns (Order); }
            message GetOrder { int32 id = 1; }
            message Order {
              enum State { OPEN = 0; PAID = 1; }
              message Line { string sku = 1; map<string, Line> parts = 2; }
              int64 number = 1 [deprecated = true, json_name = "no;"];
              State state = 2;
              string note = 3;
              repeated Line lines = 5;
              oneof payment { string card = 6; string iban = 7; }
              google.protobuf.Timestamp at = 8;
            }
            """;

        Assert.Equal(expected, Compare("shop.orders.v1.Orders", ContractType.Grpc, ("orders.proto", proto), ("orders.proto", Replace(proto, old, next))).Result);
    }

    [Theory]
    [InlineData("", "", Compatibility.Unchanged)]
    [InlineData("""{ "name": "note", "type": "string" }""", """{ "name": "note", "type": "string" }, { "name": "total", "type": "double" }""", Compatibility.Compatible)]
    [InlineData(""", { "name": "note", "type": "string" }""", "", Compatibility.Breaking)]
    [InlineData(""", { "name": "city", "type": ["null", "string"], "default": null }""", "", Compatibility.Compatible)]
    [InlineData("""{ "name": "note", "type": "string" }""", """{ "name": "note", "type": ["null", "string"] }""", Compatibility.Breaking)]
    // The reader waits for a long: an int fits, a double does not.
    [InlineData("""{ "name": "id", "type": "long" }""", """{ "name": "id", "type": "int" }""", Compatibility.Compatible)]
    [InlineData("""{ "name": "id", "type": "long" }""", """{ "name": "id", "type": "double" }""", Compatibility.Breaking)]
    [InlineData("""{ "name": "id", "type": "long" }""", """{ "name": "id", "type": { "type": "long", "logicalType": "timestamp-millis" } }""", Compatibility.Unknown)]
    [InlineData("\"PAID\"", "\"PAID\", \"SENT\"", Compatibility.Breaking)]
    public void Should_Follow_The_Rules_Of_Avro_When_An_Event_Changes(string old, string next, Compatibility expected)
    {
        const string schema = """
            { "type": "record", "name": "OrderPlaced", "namespace": "shop", "fields": [
              { "name": "id", "type": "long" }, { "name": "state", "type": { "type": "enum", "name": "State", "symbols": ["OPEN", "PAID"] } }, { "name": "former", "type": "State" },
              { "name": "parent", "type": ["null", "OrderPlaced"], "default": null }, { "name": "note", "type": "string" }, { "name": "city", "type": ["null", "string"], "default": null }] }
            """;

        Assert.Equal(expected, Compare("orders", ContractType.Kafka, ("orders-value.avsc", schema), ("orders-value.avsc", Replace(schema, old, next))).Result);
    }

    [Fact]
    public void Should_Compare_The_Payload_When_A_Channel_Is_Described()
    {
        static string Document(string required) => $$"""
            asyncapi: 3.0.0
            info: { title: Orders, version: 1.4.0 }
            channels:
              placed:
                address: orders.placed
                messages:
                  placed: { $ref: '#/components/messages/OrderPlaced' }
            operations:
              publish: { action: send, channel: { $ref: '#/channels/placed' } }
            components:
              messages:
                OrderPlaced:
                  name: OrderPlaced
                  payload: { type: object, required: {{required}}, properties: { id: { type: string }, note: { type: string } } }
            """;

        var comparison = Compare("orders.placed", ContractType.Kafka, ("asyncapi.yaml", Document("[id, note]")), ("asyncapi.yaml", Document("[id]")));

        Assert.Equal((Compatibility.Breaking, "1.4.0", 5), (comparison.Result, comparison.After!.Version, comparison.After.Line));
        Assert.Equal(new ContractChange(Compatibility.Breaking, "OrderPlaced payload.note", "Can be missing now."), Assert.Single(comparison.Changes));
    }

    [Theory]
    [InlineData("a: &x [1]\nb: *x")]
    [InlineData("a: 1\n---\nb: 2")]
    [InlineData("a: [")]
    [InlineData("? [a, b]\n: 1")]
    [InlineData("a: 1\na: 2\n b: 3")]
    [InlineData("")]
    public void Should_Refuse_Yaml_When_It_Is_Not_A_Plain_Document(string text) => Assert.Throws<FormatException>(() => new YamlDocuments().ToJson(text));

    [Fact]
    public void Should_Survive_When_A_Document_Is_Nested_Endlessly()
    {
        Assert.Throws<FormatException>(() => new YamlDocuments().ToJson(new string('[', 200_000)));
        var proto = string.Concat(Enumerable.Repeat("message A { ", 100_000));
        Assert.Throws<FormatException>(() => new ProtoReader().Read("a.proto", proto));
    }

    [Fact]
    public void Should_Keep_The_Form_Of_Values_When_Yaml_Is_Read() => Assert.Equal(
        """{"a":"1.10","b":[1,true,null,"1"],"c":{"200":{}}}""", new YamlDocuments().ToJson("a: 1.10\nb: [1, true, ~, '1']\nc:\n  200: {}\n").GetRawText());

    [Fact]
    public void Should_Clean_And_Limit_The_Answer_When_Names_Are_Hostile()
    {
        var fields = string.Join(", ", Enumerable.Range(0, 70).Select(static item => $"\"n{item:00}\\u0000\\u202e{new string('x', 300)}\": {{ \"type\": \"string\" }}"));

        var comparison = OpenApi(Response("{ \"type\": \"object\" }"), Response($"{{ \"type\": \"object\", \"properties\": {{ {fields} }} }}"));

        Assert.Equal((ContractComparison.MaxChanges, 20), (comparison.Changes.Count, comparison.MoreChanges));
        Assert.All(comparison.Changes, static change => Assert.True(change.Element.Length <= 201 && !change.Element.Any(char.IsControl) && !change.Element.Contains('\u202e')));
    }

    private static string Replace(string text, string old, string next)
    {
        if (old.Length == 0)
        {
            return text;
        }

        Assert.Contains(old, text);
        return text.Replace(old, next, StringComparison.Ordinal);
    }

    private static string Response(string schema) => $$"""{ "responses": { "200": { "content": { "application/json": { "schema": {{schema}} } } } } }""";

    private static string Request(string schema) => $$"""{ "requestBody": { "required": true, "content": { "application/json; charset=utf-8": { "schema": {{schema}} } } } }""";

    private static ContractComparison OpenApi(string before, string after, string beforeEnd = "", string afterEnd = "")
    {
        return Compare("GET /orders/{}", ContractType.Http, ("openapi.json", Document(before, beforeEnd)), ("openapi.json", Document(after, afterEnd)));

        static string Document(string operation, string end) => $$"""{ "openapi": "3.1.0", "paths": { "/orders/{id}": { "get": {{operation}} } }{{end}} }""";
    }

    private static ContractComparison Compare(string contract, ContractType type, (string Path, string Text) before, (string Path, string Text) after)
    {
        return SchemaComparer.Compare(ComparisonBasis.EarlierCommit, Read(before), Read(after));

        PlacedSchema Read((string Path, string Text) file)
        {
            var facts = new ContractFacts(new YamlDocuments().ToJson);
            facts.Read(new SourceEntry(file.Path, SourceEntryKind.File, "id", file.Text.Length), file.Text);
            Assert.Empty(facts.Unreadable);
            var schema = Assert.Single(facts.SchemasOf(type, contract));
            return new PlacedSchema(schema, new SchemaPlace(RepositoryId.Parse("api"), CommitSha.Parse(new string('a', 40)), schema.Path, schema.Line, file.Text, schema.Version));
        }
    }
}
