// ---------------------------------------------------------------
// Copyright (c) Paul.Ward@ccoder.co.uk
// ---------------------------------------------------------------

using System;
using System.Linq;
using System.Threading.Tasks;

using cCoder.Security.Models.Entities;

namespace cCoder.Security.Brokers.Storage.Interfaces;

internal interface ITenantBroker
{
    ValueTask<Tenant> InsertTenantAsync(Tenant tenant);
    ValueTask DeleteTenantAsync(Tenant tenant);
    Tenant SelectTenantForDeletion(string tenantId);
    bool SelectAnyTenants();
    IQueryable<Tenant> SelectAllTenants();
    ValueTask<Tenant> UpdateTenantAsync(Tenant tenant);
}
