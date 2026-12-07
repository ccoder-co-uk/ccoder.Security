// ---------------------------------------------------------------
// Copyright (c) Paul.Ward@ccoder.co.uk
// ---------------------------------------------------------------

using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using cCoder.Security.Models.Entities;
using FluentAssertions;
using Security.AcceptanceTests;
using Security.AcceptanceTests.Clients;
using Xunit;

namespace cCoder.Security.AcceptanceTests.Tests;

[Collection(nameof(AllTestsCollection))]
public partial class TenantApiTests(SecurityAcceptanceTestFixture fixture)
{
    [Fact]
    public async Task PortalAdministratorCanCompleteTenantCrudThroughOData()
    {
        // Given
        using HttpClient client = fixture.WebApplicationFactory.CreateClient();
        await client.Authenticate(user: "TestUser", pass: "TestPass01!");

        const string collection = "/Api/Security/Tenant";
        string id = $"tenant-crud-{Guid.NewGuid():N}";
        string resource = $"{collection}('{id}')";

        const string name = "CRUD acceptance tenant";
        JsonSerializerOptions payloadOptions = new();

        // When
        using HttpResponseMessage created = await client.PostAsJsonAsync(
            requestUri: collection,
            value: new { Id = id, Name = name, Description = "Original" },
            options: payloadOptions);
        // Then
        created.StatusCode.Should()
            .Be(expected: HttpStatusCode.Created, because: await created.Content.ReadAsStringAsync());

        try
        {
            using HttpResponseMessage listed = await client.GetAsync(requestUri: $"{collection}?$filter=Id eq '{id}'");

            listed.StatusCode.Should()
                .Be(expected: HttpStatusCode.OK);

            using JsonDocument body = JsonDocument.Parse(json: await listed.Content.ReadAsStringAsync());

            body.RootElement
                .GetProperty(propertyName: "value")
                .EnumerateArray()
                .Single()
                .GetProperty(propertyName: "Id")
                .GetString()
                .Should()
                .Be(expected: id);

            Tenant original = await client.GetFromJsonAsync<Tenant>(requestUri: resource);

            original.Id.Should()
                .Be(expected: id);

            original.Description.Should()
                .Be(expected: "Original");

            using HttpResponseMessage updated = await client.PutAsJsonAsync(
                requestUri: resource,
                value: new { Id = id, Name = name, Description = "Updated" },
                options: payloadOptions);

            updated.StatusCode.Should()
                .Be(expected: HttpStatusCode.OK);

            Tenant persisted = await client.GetFromJsonAsync<Tenant>(requestUri: resource);

            persisted.Id.Should()
                .Be(expected: id);

            persisted.Description.Should()
                .Be(expected: "Updated");

        }
        finally
        {
            using HttpResponseMessage deleted = await client.DeleteAsync(requestUri: resource);

            deleted.StatusCode.Should()
                .Be(expected: HttpStatusCode.NoContent);

        }

        using HttpResponseMessage missing = await client.GetAsync(requestUri: resource);

        missing.StatusCode.Should()
                .Be(expected: HttpStatusCode.NotFound);

    }
}