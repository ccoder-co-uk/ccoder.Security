// ---------------------------------------------------------------
// Copyright (c) Paul.Ward@ccoder.co.uk
// ---------------------------------------------------------------

using cCoder.Security.Models.Entities;
using cCoder.Security.Services.Aggregations.Interfaces;

namespace cCoder.Security.Services.Orchestrations.Interfaces;

public interface ITenantOrchestrationService : ITenantAggregationService
{
    Tenant FindTenantForDeletion(string tenantId);
}
