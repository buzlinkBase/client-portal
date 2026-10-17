using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Security;
using FluentAssertions;

namespace ClientPortal.Tests;

public class ActorPermissionTests
{
    private static Actor Of(bool agency, bool admin, params string[] held) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "x", agency, admin, held.ToHashSet());

    [Fact]
    public void Client_admin_only_holds_what_the_agency_switched_on()
    {
        var admin = Of(false, true, Permissions.UsersView, Permissions.TimeLogsView);

        admin.Has(Permissions.TimeLogsView).Should().BeTrue();
        admin.Has(Permissions.InvoicesView).Should().BeFalse();
    }

    [Fact]
    public void Agency_actor_is_not_limited_by_client_switches()
    {
        Of(true, false).Has(Permissions.InvoicesView).Should().BeTrue();
    }
}
