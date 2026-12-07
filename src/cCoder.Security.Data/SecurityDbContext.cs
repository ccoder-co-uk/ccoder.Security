// ---------------------------------------------------------------
// Copyright (c) Paul.Ward@ccoder.co.uk
// ---------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;

using cCoder.Security.Models.Configurations;
using cCoder.Security.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace cCoder.Security.Data.EF;

public partial class SecurityDbContext(
    ISSOAuthInfo authInfo,
    DbContextOptions<SecurityDbContext> options)
        : DbContext(options)
{
    public DbSet<SSOUser> Users { get; set; }
    public DbSet<SSORole> Roles { get; set; }

    public DbSet<SSOUserRole> UserRoles { get; set; }
    public DbSet<Token> Tokens { get; set; }

    public DbSet<Tenant> Tenants { get; set; }
    public DbSet<TenantAnalysis> TenantAnalysis { get; set; }

    public DbSet<Session> Sessions { get; set; }
    public DbSet<UserEvent> UserEvents { get; set; }

    private SSOUser currentUser;

    private bool UserIsPortalAdmin => GetCurrentUser()
        .Roles
        .Any(predicate: r => r.Role.UsersArePortalAdmins);

    public void Migrate() =>
        Database.Migrate();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder: modelBuilder);
        ConfigureSecurityModel(modelBuilder: modelBuilder);

        IEnumerable<Microsoft.EntityFrameworkCore.Metadata.IMutableForeignKey> cascadingRelationships =
            modelBuilder.Model
                .GetEntityTypes()
                .SelectMany(selector: entityType => entityType.GetForeignKeys())
                .Where(predicate: foreignKey =>
                    !foreignKey.IsOwnership
                    && foreignKey.DeleteBehavior == DeleteBehavior.Cascade);

        foreach (Microsoft.EntityFrameworkCore.Metadata.IMutableForeignKey relationship in cascadingRelationships)
        { relationship.DeleteBehavior = DeleteBehavior.Restrict; }

        ApplyFilters(builder: modelBuilder);
    }

    private void ApplyFilters(ModelBuilder builder)
    {
        builder.Entity<SSOUser>().HasQueryFilter(filter: u => UserIsPortalAdmin || u.Id == authInfo.SSOUserId);
        builder.Entity<SSORole>().HasQueryFilter(filter: r => UserIsPortalAdmin || r.Users.Any());
        builder.Entity<SSOUserRole>().HasQueryFilter(filter: ur => ur.User != null);

        builder.Entity<Token>().HasQueryFilter(filter: t => t.User != null);
        builder.Entity<Session>().HasQueryFilter(filter: s => s.UserEvents.Any());
        builder.Entity<UserEvent>().HasQueryFilter(filter: u => u.CreatedByUser != null);

        builder.Entity<Tenant>().HasQueryFilter(filter: t =>
            CurrentUserIsSecurityAdmin
            || ReadableTenantIds.Contains(t.Id));
        builder.Entity<TenantAnalysis>().HasQueryFilter(filter: t => t.Tenant != null);
    }

    public SSOUser GetCurrentUser()
    {
        if (currentUser == null || currentUser.Id != authInfo?.SSOUserId)
        {
            string userNameRequested = authInfo?.SSOUserId ?? "Guest";
            if (userNameRequested != "Guest")
            {
                currentUser = Users
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(u => u.Roles)
                    .ThenInclude(navigationPropertyPath: ur => ur.Role)
                .FirstOrDefault(predicate: u => u.Id == userNameRequested);
            }

            currentUser ??= new SSOUser() { Id = "Guest", Roles = Array.Empty<SSOUserRole>() };
        }

        return currentUser;
    }

    protected Guid[] GetCurrentUserRoles() =>
        [.. GetCurrentUser()
            .Roles
            .Select(selector:r => r.RoleId)];

    protected Guid[] GetCurrentUserRolesForTenant(string tenantId) =>
        [.. GetCurrentUser()
            .Roles
            .Where(predicate:r => r.Role.TenantId == tenantId)
            .Select(selector:r => r.RoleId)];

    private bool CurrentUserIsSecurityAdmin =>
        GetCurrentUser().Roles.Any(predicate: membership =>
            RoleGrants(membership.Role, "security_admin"));

    private string[] ReadableTenantIds =>
        [.. GetCurrentUser().Roles
            .Where(predicate: membership => RoleGrants(membership.Role, "tenant_read"))
            .Select(selector: membership => membership.Role.TenantId)];

    private static bool RoleGrants(SSORole role, string privilege) =>
        role?.Privs?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains(privilege, StringComparer.Ordinal) == true;

    public void UserIsPortalAdminWithPrivilege(string privilege)
    {
        if (!Tenants.IgnoreQueryFilters().Any())
        { return; }

        var userRoles = GetCurrentUserRoles();

        bool passed = Roles
            .IgnoreQueryFilters()
            .Any(predicate: r => userRoles.Contains(value: r.Id) && (r.Privs.Contains(value: privilege) && r.UsersArePortalAdmins) || (r.Privs.Contains(value: "security_admin"))) ||
                !Roles.IgnoreQueryFilters().Any();

        if (!passed)
        { throw new SecurityException($"Privilege '{privilege}' is not granted as current user is not portal admin: '{GetCurrentUser().Id}'"); }
    }
    public void UserHasPrivilege(string privilege, string tenantId)
    {
        if (privilege is "tenant_read" or "tenant_update" or "tenant_delete" or "tenant_create")
        {
            bool granted = GetCurrentUser().Roles.Any(predicate: membership =>
                RoleGrants(membership.Role, "security_admin")
                || ((string.IsNullOrWhiteSpace(tenantId) || membership.Role?.TenantId == tenantId)
                    && RoleGrants(membership.Role, privilege)));

            if (!granted)
            { throw new SecurityException($"Tenant privilege '{privilege}' is not granted to the caller."); }

            return;
        }

        Guid[] userRoles = string.IsNullOrWhiteSpace(value: tenantId)
            ? GetCurrentUserRoles()
            : GetCurrentUserRolesForTenant(tenantId: tenantId);

        bool passed = Roles.Any(predicate: r => userRoles.Contains(value: r.Id) && (r.Privs.Contains(value: privilege) || r.Privs.Contains(value: "security_admin")));

        if (!passed)
        { throw new SecurityException($"Privilege '{privilege}' is not granted for user: {GetCurrentUser().Id}"); }
    }

    public IQueryable<UserActivity> GetUserActivity() =>
        UserEvents.IgnoreQueryFilters()
            .Select(selector: ue => new UserActivity
            {
                TenantId = ue.TenantId,
                TenantName = ue.Tenant.Name,
                TenantDescription = ue.Tenant.Description,
                TenantCreatedBy = ue.Tenant.CreatedBy,
                TenantLastUpdatedBy = ue.Tenant.LastUpdatedBy,
                TenantCreatedOn = ue.Tenant.CreatedOn,
                TenantLastUpdated = ue.Tenant.LastUpdated,

                UserId = ue.CreatedBy,
                UserDisplayName = ue.CreatedByUser.DisplayName,
                UserEmail = ue.CreatedByUser.Email,
                UserPhoneNumber = ue.TenantId,

                EventId = ue.Id,
                EventName = ue.EventName,
                EventValue = ue.Value,
                EventCreatedOn = ue.CreatedOn,

                SessionId = ue.SessionId
            });
}
