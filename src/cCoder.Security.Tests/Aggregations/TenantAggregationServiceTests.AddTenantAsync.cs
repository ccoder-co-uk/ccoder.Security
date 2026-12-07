// ---------------------------------------------------------------
// Copyright (c) Paul.Ward@ccoder.co.uk
// ---------------------------------------------------------------

using System.Linq;
using System;
using System.Threading.Tasks;
using cCoder.Security.Models.Entities;
using cCoder.Security.Models.Exceptions;
using cCoder.Security.Models;
using FluentAssertions;
using Moq;
using Xunit;

namespace cCoder.Security.Tests.Aggregations;

public partial class TenantAggregationServiceTests
{
    [Fact]
    public async Task ShouldBootstrapFirstTenantWithPortalAdministratorsRoleWithoutMembershipWhenBootstrapUserIsMissing()
    {
        // Given
        DenyTenantCreation();

        Tenant inputTenant = new()
        {
            Id = "tenant-1",
            Name = "Tenant One",
            CreatedBy = "setup-admin"
        };

        tenantProcessingServiceMock
            .Setup(expression: x => x.GetAllTenants())
            .Returns(value: Array.Empty<Tenant>()
                                .AsQueryable());

        tenantProcessingServiceMock
            .Setup(expression: x => x.AddTenantAsync(item:inputTenant))
            .Returns(value: new ValueTask<Tenant>(inputTenant));

        authorizationProcessingServiceMock
            .Setup(expression: service => service.GetAuthorizationContext())
            .Returns(value: new AuthorizationContext
            {
                CurrentUser = new SSOUser { Id = "Guest" },
                Privileges = new[]
                {
                    new SSOPrivilege { Id = "tenant_read" },
                    new SSOPrivilege { Id = "tenant_admin" },
                    new SSOPrivilege { Id = "tenant_create" }
                }
            });

        roleProcessingServiceMock
            .Setup(expression: x => x.AddSSORoleAsync(item:It.IsAny<SSORole>()))
            .ReturnsAsync(valueFunction: (SSORole role) => role);

        userProcessingServiceMock
            .Setup(expression: x => x.FindById(ssoUserId:"setup-admin"))
            .Returns(value: (SSOUser)null);

        // When
        Tenant result = await tenantAggregationService.AddTenantAsync(
            item: inputTenant);

        // Then
        result.Should()
            .BeSameAs(expected: inputTenant);

        roleProcessingServiceMock.Verify(
expression: x => x.AddSSORoleAsync(item: It.Is<SSORole>(match:role =>
                role.Name == "Administrators"
                && role.UsersArePortalAdmins
                && role.TenantId == inputTenant.Id
                && role.Privs.Contains(value:"tenant_create"))),
times: Times.Once);

        userRoleProcessingServiceMock.Verify(
expression: x => x.AddSSOUserRoleAsync(item: It.IsAny<SSOUserRole>()),
times: Times.Never);

        authorizationProcessingServiceMock.Verify(
            expression: service =>
                service.EnsureUserIsPortalAdminWithPrivilege(
                    privilege: It.IsAny<string>()),
            times: Times.Never);
    }

    [Fact]
    public async Task ShouldBootstrapFirstTenantAndAttachMembershipWhenBootstrapUserAlreadyExists()
    {
        // Given
        DenyTenantCreation();

        Tenant inputTenant = new()
        {
            Id = "tenant-1",
            Name = "Tenant One",
            CreatedBy = "setup-admin"
        };

        tenantProcessingServiceMock
            .Setup(expression: x => x.GetAllTenants())
            .Returns(value: Array.Empty<Tenant>()
                                .AsQueryable());

        tenantProcessingServiceMock
            .Setup(expression: x => x.AddTenantAsync(item:inputTenant))
            .Returns(value: new ValueTask<Tenant>(inputTenant));

        authorizationProcessingServiceMock
            .Setup(expression: service => service.GetAuthorizationContext())
            .Returns(value: new AuthorizationContext
            {
                CurrentUser = new SSOUser { Id = "Guest" },
                Privileges = new[]
                {
                    new SSOPrivilege { Id = "tenant_read" },
                    new SSOPrivilege { Id = "tenant_admin" },
                    new SSOPrivilege { Id = "tenant_create" }
                }
            });

        roleProcessingServiceMock
            .Setup(expression: x => x.AddSSORoleAsync(item:It.IsAny<SSORole>()))
            .ReturnsAsync(valueFunction: (SSORole role) => role);

        userProcessingServiceMock
            .Setup(expression: x => x.FindById(ssoUserId:"setup-admin"))
            .Returns(value: new SSOUser { Id = "setup-admin" });

        userRoleProcessingServiceMock
            .Setup(expression: x => x.AddSSOUserRoleAsync(item:It.IsAny<SSOUserRole>()))
            .ReturnsAsync(valueFunction: (SSOUserRole userRole) => userRole);

        // When
        await tenantAggregationService.AddTenantAsync(item: inputTenant);

        // Then
        userRoleProcessingServiceMock.Verify(
expression: x => x.AddSSOUserRoleAsync(item: It.Is<SSOUserRole>(match:userRole =>
                userRole.UserId == "setup-admin")),
times: Times.Once);
    }

    [Fact]
    public async Task ShouldRequireCreatedByWhenBootstrappingFirstTenantWithoutAuthenticatedUser()
    {
        // Given
        DenyTenantCreation();

        Tenant inputTenant = new()
        {
            Id = "tenant-1",
            Name = "Tenant One",
            CreatedBy = string.Empty
        };

        tenantProcessingServiceMock
            .Setup(expression: x => x.GetAllTenants())
            .Returns(value: Array.Empty<Tenant>()
                                .AsQueryable());

        tenantProcessingServiceMock
            .Setup(expression: x => x.AddTenantAsync(item:inputTenant))
            .Returns(value: new ValueTask<Tenant>(inputTenant));

        authorizationProcessingServiceMock
            .Setup(expression: service => service.GetAuthorizationContext())
            .Returns(value: new AuthorizationContext
            {
                CurrentUser = new SSOUser { Id = "Guest" },
                Privileges = Array.Empty<SSOPrivilege>()
            });

        // When
        Func<Task> act = async () =>
            await tenantAggregationService.AddTenantAsync(item: inputTenant);

        // Then
        await act.Should()
            .ThrowAsync<SecurityAggregationServiceException>();
    }

    [Fact]
    public async Task ShouldRequireCreatePrivilegeForSubsequentTenants()
    {
        // Given
        Tenant inputTenant = new()
        {
            Id = "tenant-2",
            Name = "Tenant Two",
            CreatedBy = "existing-admin"
        };

        tenantProcessingServiceMock
            .Setup(expression: x => x.GetAllTenants())
            .Returns(value: new[] { new Tenant { Id = "tenant-1", Name = "Existing" } }.AsQueryable());

        authorizationProcessingServiceMock
            .Setup(expression: service =>
                service.EnsureUserHasPrivilege(
                    privilege: "tenant_create", tenantId: null));

        tenantProcessingServiceMock
            .Setup(expression: x => x.AddTenantAsync(item:inputTenant))
            .Returns(value: new ValueTask<Tenant>(inputTenant));

        authorizationProcessingServiceMock
            .Setup(expression: service => service.GetAuthorizationContext())
            .Returns(value: new AuthorizationContext
            {
                CurrentUser = new SSOUser { Id = "existing-admin" },
                Privileges = Array.Empty<SSOPrivilege>()
            });

        roleProcessingServiceMock
            .Setup(expression: x => x.AddSSORoleAsync(item:It.IsAny<SSORole>()))
            .ReturnsAsync(valueFunction: (SSORole role) => role);

        userProcessingServiceMock
            .Setup(expression: x => x.FindById(ssoUserId:"existing-admin"))
            .Returns(value: new SSOUser { Id = "existing-admin" });

        userRoleProcessingServiceMock
            .Setup(expression: x => x.AddSSOUserRoleAsync(item:It.IsAny<SSOUserRole>()))
            .ReturnsAsync(valueFunction: (SSOUserRole userRole) => userRole);

        // When
        await tenantAggregationService.AddTenantAsync(item: inputTenant);

        // Then
        authorizationProcessingServiceMock.Verify(
            expression: service =>
                service.EnsureUserHasPrivilege(
                    privilege: "tenant_create", tenantId: null),
            times: Times.Once);

        roleProcessingServiceMock.Verify(
expression: x => x.AddSSORoleAsync(item: It.Is<SSORole>(match:role =>
                role.Name == "Tenant Two Admins"
                && !role.UsersArePortalAdmins
                && role.Privs == "api_metadata_read,tenant_read,tenant_admin")),
times: Times.Once);

        userRoleProcessingServiceMock.Verify(
expression: x => x.AddSSOUserRoleAsync(item: It.Is<SSOUserRole>(match:userRole => userRole.UserId == "existing-admin")),
times: Times.Once);
    }

    [Fact]
    public async Task ShouldCheckCreatePrivilegeBeforeLookingUpTenants()
    {
        // Given
        Tenant tenant = new() { Id = "new-tenant", Name = "New Tenant", CreatedBy = "setup-admin" };
        bool privilegeChecked = false;

        authorizationProcessingServiceMock
            .Setup(expression: service => service.EnsureUserHasPrivilege(
                privilege: "tenant_create", tenantId: null))
            .Callback<string, string>((_, _) => privilegeChecked = true);

        tenantProcessingServiceMock
            .Setup(expression: service => service.GetAllTenants())
            .Returns(valueFunction: () =>
            {
                privilegeChecked.Should()
                    .BeTrue(because: "tenant visibility must not be used before checking the caller's create privilege");

                return new[] { new Tenant { Id = "existing-tenant" } }.AsQueryable();
            });

        tenantProcessingServiceMock
            .Setup(expression: service => service.AddTenantAsync(item: tenant))
            .ReturnsAsync(value: tenant);

        authorizationProcessingServiceMock
            .Setup(expression: service => service.GetAuthorizationContext())
            .Returns(value: new AuthorizationContext { CurrentUser = new SSOUser { Id = "setup-admin" } });

        roleProcessingServiceMock
            .Setup(expression: service => service.AddSSORoleAsync(item: It.IsAny<SSORole>()))
            .ReturnsAsync(valueFunction: (SSORole role) => role);

        userProcessingServiceMock
            .Setup(expression: service => service.FindById(ssoUserId: "setup-admin"))
            .Returns(value: (SSOUser)null);

        // When
        Tenant result = await tenantAggregationService.AddTenantAsync(item: tenant);

        // Then
        result.Id.Should().Be(expected: tenant.Id);
    }

    [Fact]
    public async Task ShouldKeepCreationDeniedWhenAnInvisibleTenantExists()
    {
        // Given
        DenyTenantCreation();
        Tenant tenant = new() { Id = "new-tenant", Name = "New Tenant" };

        tenantProcessingServiceMock
            .Setup(expression: service => service.GetAllTenants())
            .Returns(value: Array.Empty<Tenant>().AsQueryable());

        tenantProcessingServiceMock
            .Setup(expression: service => service.AnyTenants())
            .Returns(value: true);

        // When
        Func<Task> create = async () => await tenantAggregationService.AddTenantAsync(item: tenant);

        // Then
        await create.Should()
            .ThrowAsync<SecurityAggregationValidationException>();

        tenantProcessingServiceMock.Verify(
            expression: service => service.AddTenantAsync(item: It.IsAny<Tenant>()),
            times: Times.Never);
    }

    private void DenyTenantCreation()
    {
        tenantProcessingServiceMock
            .Setup(expression: service => service.AnyTenants())
            .Returns(value: false);

        authorizationProcessingServiceMock
            .Setup(expression: service => service.EnsureUserHasPrivilege(
                privilege: "tenant_create", tenantId: null))
            .Throws(exception: new SecurityProcessingValidationException(
                innerException: new SecurityValidationException(
                    innerException: new System.Security.SecurityException("Tenant creation denied."))));
    }
}
