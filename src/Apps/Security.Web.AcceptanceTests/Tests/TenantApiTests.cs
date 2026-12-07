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
using cCoder.Security.Data.EF;
using cCoder.Security.Data.EF.Interfaces;
using cCoder.Security.Models.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Security.AcceptanceTests;
using Security.AcceptanceTests.Clients;
using Xunit;

namespace cCoder.Security.AcceptanceTests.Tests;

[Collection(nameof(AllTestsCollection))]
public partial class TenantApiTests(SecurityAcceptanceTestFixture fixture)
{
    [Fact]
    public async Task TenantPrivilegesAreScopedAndSecurityAdminIsGlobalWithoutPortalFlag()
    {
        // Given
        using HttpClient client = fixture.WebApplicationFactory.CreateClient();
        await client.Authenticate(user: "TestUser", pass: "TestPass01!");

        const string collection = "/Api/Security/Tenant";
        string ownId = $"scope-a-{Guid.NewGuid():N}";
        string otherId = $"scope-b-{Guid.NewGuid():N}";
        string own = $"{collection}('{ownId}')";
        string other = $"{collection}('{otherId}')";
        JsonSerializerOptions options = new();

        using HttpResponseMessage first = await client.PostAsJsonAsync(
            requestUri: collection, value: new { Id = ownId, Name = "Scoped A", Description = "Acceptance A" }, options: options);

        using HttpResponseMessage second = await client.PostAsJsonAsync(
            requestUri: collection, value: new { Id = otherId, Name = "Scoped B", Description = "Acceptance B" }, options: options);

        first.EnsureSuccessStatusCode();
        second.EnsureSuccessStatusCode();

        using IServiceScope scope = fixture.WebApplicationFactory.Services.CreateScope();

        using SecurityDbContext database = scope.ServiceProvider
            .GetRequiredService<ISecurityDbContextFactory>()
            .CreateDbContext(ignoreAuthInfo: true);

        SSORole owner = await database.Roles.IgnoreQueryFilters()
            .SingleAsync(predicate: role => role.TenantId == "default" && role.UsersArePortalAdmins);

        SSORole ownedRole = await database.Roles.IgnoreQueryFilters()
            .SingleAsync(predicate: role => role.TenantId == ownId);

        SSORole otherRole = await database.Roles.IgnoreQueryFilters()
            .SingleAsync(predicate: role => role.TenantId == otherId);

        string originalPrivileges = owner.Privs;

        try
        {
            // When
            owner.Privs = "tenant_read";
            owner.UsersArePortalAdmins = false;
            ownedRole.Privs = "tenant_read,tenant_update,tenant_delete";
            otherRole.Privs = "tenant_admin";
            await database.SaveChangesAsync();

            // Then
            await AssertStatusAsync(response: await client.GetAsync(requestUri: own), expected: HttpStatusCode.OK);
            await AssertStatusAsync(response: await client.GetAsync(requestUri: other), expected: HttpStatusCode.NotFound);

            using HttpResponseMessage list = await client.GetAsync(requestUri: collection);
            string listed = await list.Content.ReadAsStringAsync();

            listed.Should()
                .Contain(expected: ownId);

            listed.Should()
                .NotContain(unexpected: otherId);

            await AssertStatusAsync(
                response: await client.PutAsJsonAsync(
                    requestUri: own, value: new { Id = ownId, Name = "Scoped update", Description = "Acceptance A" }, options: options),
                expected: HttpStatusCode.OK);

            await AssertStatusAsync(
                response: await client.PutAsJsonAsync(
                    requestUri: other, value: new { Id = otherId, Name = "Denied update", Description = "Acceptance B" }, options: options),
                expected: HttpStatusCode.Forbidden);

            await AssertStatusAsync(response: await client.DeleteAsync(requestUri: other), expected: HttpStatusCode.Forbidden);
            ownedRole.Privs = "tenant_delete";
            await database.SaveChangesAsync();
            await AssertStatusAsync(response: await client.DeleteAsync(requestUri: own), expected: HttpStatusCode.NoContent);

            owner.Privs = "security_admin";
            owner.UsersArePortalAdmins = false;
            await database.SaveChangesAsync();
            await AssertStatusAsync(response: await client.GetAsync(requestUri: other), expected: HttpStatusCode.OK);

            await AssertStatusAsync(
                response: await client.PutAsJsonAsync(
                    requestUri: other, value: new { Id = otherId, Name = "Global update", Description = "Acceptance B" }, options: options),
                expected: HttpStatusCode.OK);

            await AssertStatusAsync(response: await client.DeleteAsync(requestUri: other), expected: HttpStatusCode.NoContent);
        }
        finally
        {
            owner.Privs = originalPrivileges;
            owner.UsersArePortalAdmins = true;
            await database.SaveChangesAsync();
        }
    }

    private static async Task AssertStatusAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        using (response)
        {
            response.StatusCode.Should()
                .Be(expected: expected, because: await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task TenantRoleCannotBorrowAnotherRolesGlobalGrant()
    {
        // Given
        using HttpClient client = fixture.WebApplicationFactory.CreateClient();
        await client.Authenticate(user: "TestUser", pass: "TestPass01!");

        using IServiceScope scope = fixture.WebApplicationFactory.Services.CreateScope();

        using SecurityDbContext database = scope.ServiceProvider
            .GetRequiredService<ISecurityDbContextFactory>()
            .CreateDbContext(ignoreAuthInfo: true);

        SSORole callerRole = await database.Roles.IgnoreQueryFilters()
            .SingleAsync(predicate: role => role.TenantId == "default" && role.UsersArePortalAdmins);

        string originalPrivileges = callerRole.Privs;
        bool originalPortalAdmin = callerRole.UsersArePortalAdmins;
        callerRole.Privs = "tenant_read";
        callerRole.UsersArePortalAdmins = false;

        SSORole unrelatedRole = new()
        {
            Id = Guid.NewGuid(),
            TenantId = "default",
            Name = "Unassigned global role",
            Privs = "security_admin"
        };

        database.Roles.Add(entity: unrelatedRole);
        await database.SaveChangesAsync();

        try
        {
            // When
            using HttpResponseMessage own = await client.GetAsync(requestUri: "/Api/Security/Tenant('default')");

            using HttpResponseMessage denied = await client.PutAsJsonAsync(
                requestUri: "/Api/Security/Tenant('default')",
                value: new { Id = "default", Name = "default", Description = "Acceptance test tenant" },
                options: new JsonSerializerOptions());

            // Then
            own.StatusCode.Should()
                .Be(expected: HttpStatusCode.OK);

            denied.StatusCode.Should()
                .Be(expected: HttpStatusCode.Forbidden);
        }
        finally
        {
            callerRole.Privs = originalPrivileges;
            callerRole.UsersArePortalAdmins = originalPortalAdmin;
            database.Roles.Remove(entity: unrelatedRole);
            await database.SaveChangesAsync();
        }
    }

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