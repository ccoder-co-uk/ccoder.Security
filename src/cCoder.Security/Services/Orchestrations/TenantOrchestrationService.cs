// ---------------------------------------------------------------
// Copyright (c) Paul.Ward@ccoder.co.uk
// ---------------------------------------------------------------

using System;
using System.Linq;
using System.Threading.Tasks;
using System.ComponentModel.DataAnnotations;
using cCoder.Eventing;
using cCoder.Eventing.Brokers;
using cCoder.Eventing.Models;
using cCoder.Eventing.Models.Exceptions;
using cCoder.Security.Brokers.Events;
using cCoder.Security.Models.Entities;
using cCoder.Security.Models.Events;
using cCoder.Security.Models.Exceptions;
using cCoder.Security.Services.Orchestrations.Interfaces;
using cCoder.Security.Services.Processings;
using cCoder.Security.Services.Processings.Interfaces;

namespace cCoder.Security.Services.Orchestrations;

internal sealed partial class TenantOrchestrationService(
    ITenantProcessingService tenantProcessingService,
    ISSOUserProcessingService userProcessingService,
    ISSORoleProcessingService roleProcessingService,
    ISSOUserRoleProcessingService userRoleProcessingService,
    IAuthorizationProcessingService authorizationProcessingService,
    ITenantDeletedEventBroker tenantDeletedEventBroker,
    ILocalEventBroker localEventBroker)
        : ITenantOrchestrationService
{
    public IQueryable<Tenant> GetAllTenants() =>
        TryCatch(operation: () =>
        {
            return GetAllTenantsCore();
        });

    public ValueTask<Tenant> AddTenantAsync(Tenant newTenant) =>
        TryCatch<Tenant>(operation: async () =>
        {
            ValidateTenantOnAdd(newTenant: newTenant);

            return await AddTenantCoreAsync(newTenant: newTenant);
        });

    public Tenant FindTenantForDeletion(string tenantId) =>
        TryCatch(operation: () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(argument: tenantId);

            authorizationProcessingService.EnsureUserHasPrivilege(
                privilege: "tenant_delete", tenantId: tenantId);

            return tenantProcessingService.FindTenantForDeletion(tenantId: tenantId);
        });

    public ValueTask DeleteTenantAsync(Tenant deletedTenant) =>
        TryCatch(operation: async () =>
        {
            ValidateTenantOnDelete(deletedTenant: deletedTenant);

            await DeleteTenantCoreAsync(deletedTenant: deletedTenant);
        });

    public ValueTask<Tenant> UpdateTenantAsync(Tenant updatedTenant) =>
        TryCatch<Tenant>(operation: async () =>
        {
            ValidateTenantOnUpdate(updatedTenant: updatedTenant);

            return await UpdateTenantCoreAsync(updatedTenant: updatedTenant);
        });

    private IQueryable<Tenant> GetAllTenantsCore()
    {
        authorizationProcessingService.EnsureUserHasPrivilege(
            privilege: "tenant_read");

        return tenantProcessingService.GetAllTenants();
    }

    private async ValueTask<Tenant> AddTenantCoreAsync(Tenant newTenant)
    {
        bool isFirstTenant = false;

        try
        {
            authorizationProcessingService.EnsureUserHasPrivilege(
                privilege: "tenant_create");
        }
        catch (SecurityProcessingValidationException exception)
            when (exception.InnerException?.InnerException is System.Security.SecurityException)
        {
            if (tenantProcessingService.AnyTenants())
            {
                throw;
            }

            isFirstTenant = true;
        }

        var existing = tenantProcessingService
            .GetAllTenants()
            .FirstOrDefault(predicate: t => t.Id == newTenant.Id);

        if (existing != null)
        { throw new ValidationException($"Tenant '{newTenant.Id}' already exists."); }

        var dbTenant = await tenantProcessingService.AddTenantAsync(item: newTenant);

        string bootstrapUserId = ResolveBootstrapUserId(tenant: newTenant, isFirstTenant: isFirstTenant);

        string[] rolePrivileges = isFirstTenant
            ? [.. authorizationProcessingService
                .GetAuthorizationContext()
                .Privileges
                .Select(selector: privilege => privilege.Id)]
            : ["api_metadata_read", "tenant_read", "tenant_admin"];

        var role = await roleProcessingService.AddSSORoleAsync(item: new SSORole()
        {
            UsersArePortalAdmins = isFirstTenant,
            Name = isFirstTenant ? "Administrators" : $"{newTenant.Name} Admins",
            Description = isFirstTenant ? "Bootstrap tenant administrators" : $"{newTenant.Name} Admins",
            Privs = string.Join(separator: ',', value: rolePrivileges),
            TenantId = newTenant.Id
        });

        if (BootstrapUserExists(userId: bootstrapUserId))
        {
            await userRoleProcessingService.AddSSOUserRoleAsync(item: new SSOUserRole()
            {
                UserId = bootstrapUserId,
                RoleId = role.Id
            });
        }

        return dbTenant;
    }

    private async ValueTask DeleteTenantCoreAsync(Tenant deletedTenant)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(argument: deletedTenant.Id);

        authorizationProcessingService
            .EnsureUserHasPrivilege(
                privilege: "tenant_delete", tenantId: deletedTenant.Id);

        try
        {
            await localEventBroker.DispatchAsync(name: "tenant_delete", data: deletedTenant.Id);
        }
        catch (LocalEventRejectedException rejection)
        {
            TenantDeletionRejection reason = rejection.Code switch
            {
                "linked_apps" => TenantDeletionRejection.LinkedApplications,
                "linked_bucket_tree" => TenantDeletionRejection.LinkedBucketTree,
                _ => TenantDeletionRejection.DependentResource
            };

            throw new TenantDeletionRejectedException(reason: reason);
        }

        await tenantProcessingService.DeleteTenantAsync(item: deletedTenant);

        string actorUserId = authorizationProcessingService
            .GetAuthorizationContext()
            .CurrentUser?.Id;

        await tenantDeletedEventBroker.RaiseTenantDeletedEventAsync(
            message: new EventMessage<SecurityAccountEvent>
            {
                AuthInfo = new EventAuthInfo
                {
                    SSOUserId = actorUserId ?? "Guest"
                },
                Data = new SecurityAccountEvent
                {
                    ActorUserId = actorUserId,
                    Kind = SecurityAccountEventKind.TenantDeleted,
                    Tenant = new Tenant
                    {
                        Id = deletedTenant.Id
                    }
                }
            });
    }

    private async ValueTask<Tenant> UpdateTenantCoreAsync(Tenant updatedTenant)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(argument: updatedTenant.Id);

        authorizationProcessingService
            .EnsureUserHasPrivilege(
                privilege: "tenant_update", tenantId: updatedTenant.Id);

        return await tenantProcessingService.UpdateTenantAsync(item: updatedTenant);
    }

    private string ResolveBootstrapUserId(Tenant tenant, bool isFirstTenant)
    {
        string currentUserId = authorizationProcessingService
            .GetAuthorizationContext()
            .CurrentUser?.Id;

        if (!string.IsNullOrWhiteSpace(value: currentUserId) &&
            !string.Equals(a: currentUserId, b: "Guest", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return currentUserId;
        }

        if (!string.IsNullOrWhiteSpace(value: tenant?.CreatedBy))
        { return tenant.CreatedBy; }

        if (isFirstTenant)
        { throw new ValidationException("CreatedBy is required when bootstrapping the first tenant."); }

        return null;
    }

    private bool BootstrapUserExists(string userId) =>
        !string.IsNullOrWhiteSpace(value: userId)
        && userProcessingService.FindById(ssoUserId: userId) is not null;
}
