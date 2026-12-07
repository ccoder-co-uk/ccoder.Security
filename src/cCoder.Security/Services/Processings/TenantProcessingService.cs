// ---------------------------------------------------------------
// Copyright (c) Paul.Ward@ccoder.co.uk
// ---------------------------------------------------------------

using System;
using System.Linq;
using System.Threading.Tasks;

using cCoder.Security.Models.Entities;
using cCoder.Security.Services.Foundations.Interfaces;
using cCoder.Security.Services.Processings.Interfaces;

namespace cCoder.Security.Services.Processings;

internal sealed partial class TenantProcessingService(ITenantService tenantService)
        : ITenantProcessingService
{
    public ValueTask<Tenant> AddTenantAsync(Tenant newTenant) =>
        TryCatch<Tenant>(operation: async () =>
        {
            ValidateTenantOnAdd(newTenant: newTenant);

            return await tenantService.AddTenantAsync(tenant: newTenant);
        });

    public ValueTask DeleteTenantAsync(Tenant deletedTenant) =>
        TryCatch(operation: async () =>
        {
            ValidateTenantOnDelete(deletedTenant: deletedTenant);

            await tenantService.DeleteTenantAsync(tenant: deletedTenant);
        });

    public Tenant FindTenantForDeletion(string tenantId) =>
        TryCatch(operation: () => tenantService.FindTenantForDeletion(tenantId: tenantId));

    public bool AnyTenants() =>
        TryCatch(operation: () => tenantService.AnyTenants());

    public IQueryable<Tenant> GetAllTenants() =>
        TryCatch(operation: () =>
        {
            return tenantService.GetAllTenants();
        });

    public ValueTask<Tenant> UpdateTenantAsync(Tenant updatedTenant) =>
        TryCatch<Tenant>(operation: async () =>
        {
            ValidateTenantOnUpdate(updatedTenant: updatedTenant);

            return await tenantService.UpdateTenantAsync(tenant: updatedTenant);
        });
}
