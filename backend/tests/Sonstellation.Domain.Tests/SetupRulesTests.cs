using System.Net;
using Sonstellation.Domain.Ops;

namespace Sonstellation.Domain.Tests;

/// <summary>
/// Slice 4.2 rules (ADR 0018 "Slice 4.2"): setup-access-v2 (D-52), installation-v2 (adoption), first-admin-v1 (D-51), wikimedia-contact-v1,
/// setup-finish-v1, job-lane-v1 and setup-disk-estimate-v1. MC/DC: every condition is shown to flip the outcome on its own.
/// </summary>
public sealed class SetupRulesTests
{
    private static readonly IPNetwork[] Gateway = [IPNetwork.Parse("172.31.0.1/32")];

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.8.9.10", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("172.31.0.1", true)]
    [InlineData("::ffff:172.31.0.1", true)]
    [InlineData("172.31.0.2", false)]
    [InlineData("192.168.1.20", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("::ffff:192.168.1.20", false)]
    [InlineData("fe80::1", false)]
    [InlineData("0.0.0.0", false)]
    public void Setup_access_v3_counts_loopback_and_behind_a_loopback_binding_the_configured_networks_as_local(string address, bool local) =>
        Assert.Equal(local, SetupAccess.IsLocal(IPAddress.Parse(address), Gateway, SetupBinding.Loopback, 0, forwarded: false));

    [Theory]
    // client, binding, trusted proxy hops, forwarding headers → local. MC/DC: each condition flips the outcome on its own.
    [InlineData("172.31.0.1", SetupBinding.Loopback, 0, false, true)] // the host gateway behind a port published on loopback
    [InlineData("172.31.0.2", SetupBinding.Loopback, 0, false, false)] // not in the networks
    [InlineData("172.31.0.1", SetupBinding.Direct, 0, false, false)] // no declared binding: the gateway proves nothing
    [InlineData("172.31.0.1", SetupBinding.Exposed, 0, false, false)] // published beyond loopback: anyone arrives as the gateway
    [InlineData("172.31.0.1", SetupBinding.Loopback, 1, false, false)] // a proxy is declared: setup is closed
    [InlineData("172.31.0.1", SetupBinding.Loopback, 0, true, false)] // a proxy or tunnel on this computer passed the request on
    [InlineData("127.0.0.1", SetupBinding.Direct, 0, false, true)] // a true loopback client, no Docker in between
    [InlineData("127.0.0.1", SetupBinding.Loopback, 0, false, true)]
    [InlineData("127.0.0.1", SetupBinding.Loopback, 1, false, false)] // v2 believed a proxy's word for "loopback"; v3 believes no proxy
    [InlineData("127.0.0.1", SetupBinding.Direct, 16, false, false)]
    [InlineData("127.0.0.1", SetupBinding.Direct, 0, true, false)] // loopback is where a same-host proxy connects from
    [InlineData("127.0.0.1", SetupBinding.Exposed, 0, false, false)] // exposed: nothing answers, whoever asks
    [InlineData("::1", SetupBinding.Exposed, 1, true, false)]
    public void Setup_is_local_only_without_proxies_or_forwarding_headers_and_never_behind_an_exposed_binding(
        string address, SetupBinding binding, int hops, bool forwarded, bool local) =>
        Assert.Equal(local, SetupAccess.IsLocal(IPAddress.Parse(address), Gateway, binding, hops, forwarded));

    [Theory]
    [InlineData("X-Forwarded-For")]
    [InlineData("x-forwarded-for")]
    [InlineData("Forwarded")]
    [InlineData("X-Forwarded-Host")]
    [InlineData("X-Forwarded-Proto")]
    [InlineData("X-Real-IP")]
    [InlineData("Via")]
    [InlineData("CF-Connecting-IP")]
    [InlineData("True-Client-IP")]
    public void A_header_only_a_proxy_adds_marks_the_request_as_forwarded(string name)
    {
        Assert.True(SetupAccess.IsForwarded([name]));
        Assert.True(SetupAccess.IsForwarded(["Accept", name, "Host"]));
    }

    [Fact]
    public void A_plain_browser_request_is_not_forwarded()
    {
        Assert.False(SetupAccess.IsForwarded(["Host", "Accept", "Origin", "Sec-Fetch-Site", "Cookie", "X-Forwarded", "Forwarded-For"]));
        Assert.False(SetupAccess.IsForwarded([]));
        Assert.Throws<ArgumentNullException>(() => SetupAccess.IsForwarded(null!));
        Assert.Equal(8, SetupAccess.ForwardingHeaders.Count);
    }

    [Theory]
    [InlineData(null, SetupBinding.Direct)] // not published through Docker (dotnet run, tests): the client address is the real one
    [InlineData("", SetupBinding.Direct)]
    [InlineData("  ", SetupBinding.Direct)]
    [InlineData("127.0.0.1", SetupBinding.Loopback)]
    [InlineData(" 127.0.0.1 ", SetupBinding.Loopback)]
    [InlineData("127.44.0.9", SetupBinding.Loopback)]
    [InlineData("::1", SetupBinding.Loopback)]
    [InlineData("[::1]", SetupBinding.Loopback)]
    [InlineData("0.0.0.0", SetupBinding.Exposed)]
    [InlineData("::", SetupBinding.Exposed)]
    [InlineData("192.168.1.10", SetupBinding.Exposed)]
    [InlineData("localhost", SetupBinding.Exposed)] // Docker binds addresses, not names: anything that is not a loopback address is not trusted
    [InlineData("127.0.0.1,0.0.0.0", SetupBinding.Exposed)]
    [InlineData("127.0.0.1:3000", SetupBinding.Exposed)]
    public void The_published_address_is_direct_when_unset_loopback_only_for_a_loopback_address_and_exposed_otherwise(string? value, SetupBinding binding) =>
        Assert.Equal(binding, SetupAccess.BindingOf(value));

    [Fact]
    public void An_unknown_client_is_never_local()
    {
        Assert.False(SetupAccess.IsLocal(null, Gateway, SetupBinding.Loopback, 0, forwarded: false));
        Assert.False(SetupAccess.IsLocal(null, Gateway, SetupBinding.Direct, 0, forwarded: false));
    }

    [Fact]
    public void Without_configured_networks_only_loopback_is_local()
    {
        Assert.True(SetupAccess.IsLocal(IPAddress.Loopback, [], SetupBinding.Loopback, 0, forwarded: false));
        Assert.False(SetupAccess.IsLocal(IPAddress.Parse("172.31.0.1"), [], SetupBinding.Loopback, 0, forwarded: false));
    }

    [Fact]
    public void Setup_access_needs_its_networks_and_a_sane_hop_count()
    {
        Assert.Throws<ArgumentNullException>(() => SetupAccess.IsLocal(IPAddress.Loopback, null!, SetupBinding.Loopback, 0, forwarded: false));
        Assert.Throws<ArgumentOutOfRangeException>(() => SetupAccess.IsLocal(IPAddress.Loopback, Gateway, SetupBinding.Loopback, -1, forwarded: false));
        Assert.Equal("setup-access-v3", SetupAccess.Version);
        Assert.Equal("setup-host-v2", SetupAccess.HostVersion);
        Assert.Equal("setup-origin-v2", SetupAccess.OriginVersion);
    }

    [Theory]
    // phase, local, public status → open
    [InlineData(InstallationPhase.NotStarted, true, false, true)]
    [InlineData(InstallationPhase.NotStarted, false, false, false)] // local flips it
    [InlineData(InstallationPhase.NotStarted, false, true, true)] // the public status flips it
    [InlineData(InstallationPhase.InProgress, true, false, true)]
    [InlineData(InstallationPhase.InProgress, false, true, true)]
    [InlineData(InstallationPhase.InProgress, false, false, false)]
    [InlineData(InstallationPhase.Completed, true, false, false)] // completed flips it, even for a local caller
    [InlineData(InstallationPhase.Completed, true, true, true)] // the status says "completed" to anyone: the web tier must tell it from a refusal
    [InlineData(InstallationPhase.Completed, false, true, true)]
    public void Setup_endpoints_answer_only_before_completion_and_only_locally_except_the_status(
        InstallationPhase phase, bool local, bool publicStatus, bool open) =>
        Assert.Equal(open, SetupAccess.Answers(phase, local, publicStatus));

    private static readonly string[] ExtraHosts = ["api"];

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("LOCALHOST", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.0.0.2", true)]
    [InlineData("[::1]", true)]
    [InlineData("::1", true)]
    [InlineData("api", true)] // the web container's server-side call (compose-internal name, configured)
    [InlineData("music.example.org", false)] // v2: the public web host is not accepted while setup is open (a proxy or tunnel would use it)
    [InlineData("evil.example", false)] // DNS rebinding: a hostile name that now resolves to 127.0.0.1
    [InlineData("localhost.evil.example", false)]
    [InlineData("127.0.0.1.nip.io", false)]
    [InlineData("api.evil.example", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Setup_host_v2_accepts_loopback_names_and_internal_service_names_only(string? host, bool allowed) =>
        Assert.Equal(allowed, SetupAccess.IsAllowedHost(host, ExtraHosts));

    [Fact]
    public void Without_configured_hosts_only_loopback_names_are_accepted()
    {
        Assert.True(SetupAccess.IsAllowedHost("localhost", []));
        Assert.False(SetupAccess.IsAllowedHost("api", []));
        Assert.Throws<ArgumentNullException>(() => SetupAccess.IsAllowedHost("localhost", null!));
    }

    [Theory]
    // origin, Sec-Fetch-Site, the request's own Host header → trusted
    [InlineData(null, null, "localhost:3000", true)] // a server-side call (the BFF) or a client without either header
    [InlineData(null, "same-origin", "localhost:3000", true)]
    [InlineData(null, "none", "localhost:3000", true)] // typed in the address bar
    [InlineData(null, "same-site", "localhost:3000", false)] // another port or subdomain of the same site is another origin
    [InlineData(null, "cross-site", "localhost:3000", false)]
    [InlineData(null, "CROSS-SITE", "localhost:3000", false)]
    [InlineData("http://localhost:3000", "same-origin", "localhost:3000", true)]
    [InlineData("http://LOCALHOST:3000", null, "localhost:3000", true)]
    [InlineData("http://127.0.0.1:3000", null, "127.0.0.1:3000", true)]
    [InlineData("http://[::1]:3000", null, "[::1]:3000", true)]
    [InlineData("http://localhost", null, "localhost", true)] // the default port, written or not
    [InlineData("http://localhost:80", null, "localhost", true)]
    [InlineData("http://localhost", null, "localhost:80", true)]
    [InlineData("https://localhost", null, "localhost:443", true)]
    [InlineData("http://localhost:5173", null, "localhost:3000", false)] // v2: another program's page on this computer is another origin
    [InlineData("http://localhost", null, "localhost:3000", false)]
    [InlineData("http://127.0.0.1:3000", null, "localhost:3000", false)] // another name for the same socket is another origin
    [InlineData("https://music.example.org", null, "music.example.org", false)] // v2: the public host is not accepted while setup is open
    [InlineData("http://evil.example:3000", null, "evil.example:3000", false)] // a rebound page still sends its own origin
    [InlineData("http://evil.example:3000", "same-origin", "localhost:3000", false)]
    [InlineData("http://api:8080", null, "api:8080", false)] // never a browser origin
    [InlineData("http://192.168.1.10:3000", null, "192.168.1.10:3000", false)] // an address, but not this computer
    [InlineData("http://[2001:db8::7]:3000", null, "[2001:db8::7]:3000", false)]
    [InlineData("null", null, "localhost:3000", false)] // sandboxed frames and file:// pages
    [InlineData("ftp://localhost:3000", null, "localhost:3000", false)]
    [InlineData("not a url", null, "localhost:3000", false)]
    [InlineData("http://localhost:3000/path", null, "localhost:3000", false)] // an origin has no path
    [InlineData("http://user@localhost:3000", null, "localhost:3000", false)]
    [InlineData("http://localhost:3000", "cross-site", "localhost:3000", false)]
    [InlineData("http://localhost:3000", null, null, false)] // no Host to compare with
    [InlineData("http://localhost:3000", null, "", false)]
    [InlineData("http://localhost:3000", null, "local host", false)]
    public void Setup_origin_v2_accepts_only_the_page_s_own_loopback_origin(string? origin, string? fetchSite, string? host, bool allowed) =>
        Assert.Equal(allowed, SetupAccess.IsTrustedOrigin(origin, fetchSite, host));

    [Theory]
    [InlineData(InstallationPhase.NotStarted, true, true)]
    [InlineData(InstallationPhase.NotStarted, false, false)] // no catalogue: a new installation
    [InlineData(InstallationPhase.InProgress, true, false)] // setup started: never adopted mid-way
    [InlineData(InstallationPhase.Completed, true, false)] // already completed: nothing to do
    public void Installation_v2_adopts_an_existing_catalogue_only_before_setup_started(InstallationPhase phase, bool imported, bool adopt) =>
        Assert.Equal(adopt, InstallationRules.ShouldAdopt(phase, imported));

    [Fact]
    public void Installation_rules_are_version_two() => Assert.Equal("installation-v2", InstallationRules.Version);

    [Theory]
    // setup completed, account recorded → work. MC/DC: each condition flips the outcome on its own.
    [InlineData(false, false, FirstAdminWork.CreateThenRevoke)]
    [InlineData(false, true, FirstAdminWork.RevokeOnly)] // the account is on record: Keycloak's users are never touched again
    [InlineData(true, false, FirstAdminWork.Refuse)]
    [InlineData(true, true, FirstAdminWork.Refuse)] // after completion the worker's start gives the access up, not a job
    public void First_admin_run_v1_creates_once_and_afterwards_only_gives_up_access(bool completed, bool recorded, FirstAdminWork work)
    {
        Assert.Equal(work, FirstAdminRun.Decide(completed, recorded));
        Assert.Equal("first-admin-run-v1", FirstAdminRun.Version);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(59, false)]
    [InlineData(60, false)] // exactly an hour is still in time
    [InlineData(61, true)]
    [InlineData(-5, false)] // a clock that stepped back never expires a payload early
    public void A_waiting_first_admin_payload_expires_after_an_hour(int minutes, bool expired)
    {
        var queued = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        Assert.Equal(expired, FirstAdminRun.PayloadExpired(queued, queued.AddMinutes(minutes)));
        Assert.Equal(TimeSpan.FromHours(1), FirstAdminRun.PayloadLifetime);
    }

    [Fact]
    public void Setup_audit_rows_name_what_happened_and_never_who_the_administrator_is()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var at = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var actor = new Sonstellation.Domain.Admin.Actor("setup", "setup");

        var requested = Sonstellation.Domain.Admin.AuditEntry.FirstAdminRequested(id, at, actor);
        Assert.Equal((id, at, actor, Sonstellation.Domain.Admin.AuditAction.FirstAdminRequested, "first-admin", null, null),
            (requested.Id, requested.At, requested.Actor, requested.Action, requested.Target, requested.OldValue, requested.NewValue));

        var finished = Sonstellation.Domain.Admin.AuditEntry.SetupFinished(id, at, actor);
        Assert.Equal((id, at, actor, Sonstellation.Domain.Admin.AuditAction.SetupFinished, "installation", null, null),
            (finished.Id, finished.At, finished.Actor, finished.Action, finished.Target, finished.OldValue, finished.NewValue));

        Assert.Equal("InstallationAdopted", Sonstellation.Domain.Admin.AuditAction.InstallationAdopted.ToString()); // the name the adoption function writes
        Assert.Equal("payload_expired", JobErrorCodes.PayloadExpired);
    }

    [Fact]
    public void A_valid_first_admin_has_no_errors() =>
        Assert.Empty(FirstAdminRules.Validate("maintainer@example.org", "correct horse battery", "correct horse battery"));

    [Theory]
    [InlineData(null, "email", "required")]
    [InlineData("", "email", "required")]
    [InlineData("   ", "email", "required")]
    [InlineData("maintainer", "email", "invalid")]
    [InlineData("maintainer@", "email", "invalid")]
    [InlineData("@example.org", "email", "invalid")]
    [InlineData("maintainer@example", "email", "invalid")]
    [InlineData("rob ert@example.org", "email", "invalid")]
    [InlineData("maintainer@exa mple.org", "email", "invalid")]
    [InlineData("maintainer@@example.org", "email", "invalid")]
    [InlineData("maintainer@-example.org", "email", "invalid")]
    [InlineData("maintainer@exam\nple.org", "email", "invalid")]
    [InlineData("rob\u0000ert@example.org", "email", "invalid")]
    [InlineData("rob‮ert@example.org", "email", "invalid")]
    public void A_first_admin_needs_a_plain_email_address(string? email, string field, string code) =>
        Assert.Contains((field, code), FirstAdminRules.Validate(email, "correct horse battery", "correct horse battery"));

    [Fact]
    public void An_email_address_longer_than_254_characters_is_refused()
    {
        var email = new string('a', 64) + "@" + string.Join('.', Enumerable.Repeat(new string('b', 60), 4)) + ".org";
        Assert.True(email.Length > FirstAdminRules.MaxEmailLength);
        Assert.Contains(("email", "invalid"), FirstAdminRules.Validate(email, "correct horse battery", "correct horse battery"));
    }

    [Fact]
    public void An_email_address_of_exactly_254_characters_with_a_64_character_local_part_is_accepted()
    {
        var domain = string.Join('.', Enumerable.Repeat(new string('b', 61), 3)) + "." + new string('c', 3);
        var email = new string('a', 64) + "@" + domain;
        email = email[..(FirstAdminRules.MaxEmailLength - 4)] + ".org";
        Assert.Equal(FirstAdminRules.MaxEmailLength, email.Length);
        Assert.Equal(64, email.IndexOf('@', StringComparison.Ordinal));
        Assert.Empty(FirstAdminRules.Validate(email, "correct horse battery", "correct horse battery"));
    }

    [Fact]
    public void Normalising_needs_an_address() => Assert.Throws<ArgumentNullException>(() => FirstAdminRules.Normalise(null!));

    [Fact]
    public void A_disk_estimate_needs_a_selection() => Assert.Throws<ArgumentNullException>(() => SetupDiskEstimate.Demand(null!));

    [Fact]
    public void A_local_part_longer_than_64_characters_is_refused() =>
        Assert.Contains(("email", "invalid"), FirstAdminRules.Validate(new string('a', 65) + "@example.org", "correct horse battery", "correct horse battery"));

    [Theory]
    [InlineData(null, "required")]
    [InlineData("", "required")]
    [InlineData("eleven char", "too_short")]
    public void A_first_admin_password_has_at_least_twelve_characters(string? password, string code) =>
        Assert.Contains(("password", code), FirstAdminRules.Validate("maintainer@example.org", password, password));

    [Fact]
    public void Twelve_and_one_hundred_twenty_eight_characters_are_the_bounds()
    {
        Assert.Empty(FirstAdminRules.Validate("maintainer@example.org", new string('x', 12), new string('x', 12)));
        Assert.Empty(FirstAdminRules.Validate("maintainer@example.org", new string('x', 128), new string('x', 128)));
        Assert.Contains(("password", "too_long"), FirstAdminRules.Validate("maintainer@example.org", new string('x', 129), new string('x', 129)));
    }

    [Theory]
    [InlineData("maintainer@example.org")]
    [InlineData("MAINTAINER@example.ORG")]
    public void The_password_may_not_be_the_email_address(string password) =>
        Assert.Contains(("password", "same_as_email"), FirstAdminRules.Validate("maintainer@example.org", password, password));

    [Theory]
    [InlineData("correct horse\nbattery")]
    [InlineData("correct horse\u0000battery")]
    [InlineData("correct horse\u2028battery")] // line separator
    [InlineData("correct horse\u2029battery")] // paragraph separator
    [InlineData("correct horse\uE000battery")] // private use
    [InlineData("correct horse\u0378battery")] // not assigned
    [InlineData("correct horse​battery")]
    public void Control_and_invisible_characters_are_refused_in_a_password(string password) =>
        Assert.Contains(("password", "invalid_characters"), FirstAdminRules.Validate("maintainer@example.org", password, password));

    [Fact]
    public void Letters_from_any_script_and_spaces_are_fine_in_a_password() =>
        Assert.Empty(FirstAdminRules.Validate("maintainer@example.org", "één twee drie vier ünd", "één twee drie vier ünd"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("correct horse batterY")]
    public void The_confirmation_must_repeat_the_password(string? confirmation) =>
        Assert.Contains(("passwordConfirmation", "mismatch"), FirstAdminRules.Validate("maintainer@example.org", "correct horse battery", confirmation));

    [Fact]
    public void Every_broken_field_is_reported_in_a_fixed_order() =>
        Assert.Equal([("email", "invalid"), ("password", "too_short"), ("passwordConfirmation", "mismatch")],
            FirstAdminRules.Validate("nope", "short", "other"));

    [Theory]
    [InlineData("  Maintainer@Example.ORG ", "maintainer@example.org")]
    [InlineData("maintainer@example.org", "maintainer@example.org")]
    public void The_user_name_is_the_trimmed_lower_case_address(string email, string expected) =>
        Assert.Equal(expected, FirstAdminRules.Normalise(email));

    [Theory]
    [InlineData("https://example.org/contact", true)]
    [InlineData("https://example.org", true)]
    [InlineData("https://localhost/contact", false)] // a host the world can reach
    [InlineData("maintainer@example.org", true)]
    [InlineData(" maintainer@example.org ", true)]
    [InlineData("http://example.org/contact", false)] // https only
    [InlineData("https://user:pw@example.org/", false)]
    [InlineData("ftp://example.org/", false)]
    [InlineData("example.org", false)]
    [InlineData("https://example.org/a;b", false)] // would break the User-Agent's comment syntax
    [InlineData("https://example.org/(x)", false)]
    [InlineData("https://example.org/@maintainer", true)] // an @ in an https URL's path is a URL, not an e-mail address
    [InlineData("maintainer@example.org\r\nX-Injected: 1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Wikimedia_contact_v1_is_an_https_url_or_an_email_address(string? contact, bool valid) =>
        Assert.Equal(valid, WikimediaContact.IsValid(contact));

    [Fact]
    public void A_wikimedia_contact_has_at_most_200_characters()
    {
        Assert.True(WikimediaContact.IsValid("https://example.org/" + new string('a', 180)));
        Assert.False(WikimediaContact.IsValid("https://example.org/" + new string('a', 181)));
    }

    [Fact]
    public void The_user_agent_names_the_software_and_the_contact() =>
        Assert.Equal("Sonstellation/0.1 (https://github.com/RobertAgterhuis/sonstellation; maintainer@example.org)",
            WikimediaContact.UserAgent(" maintainer@example.org "));

    [Fact]
    public void A_user_agent_is_only_built_from_a_valid_contact() =>
        Assert.Throws<ArgumentException>(() => WikimediaContact.UserAgent("not a contact"));

    [Fact]
    public void Setup_finish_is_at_version_2() => Assert.Equal("setup-finish-v2", SetupFinish.Version);

    [Theory]
    // catalogue imported, a MusicBrainz job still queued or running, admin created → missing (MC/DC: each condition alone flips its code)
    [InlineData(true, false, true, new string[0])]
    [InlineData(false, false, true, new[] { "catalogue" })]
    [InlineData(true, true, true, new[] { "catalogue" })]
    [InlineData(true, false, false, new[] { "admin" })]
    [InlineData(false, true, false, new[] { "catalogue", "admin" })]
    public void Setup_finish_v2_needs_a_settled_catalogue_and_the_admin(bool imported, bool catalogueBusy, bool admin, string[] missing) =>
        Assert.Equal(missing, SetupFinish.Missing(imported, catalogueBusy, admin));

    [Theory]
    // Only the MusicBrainz jobs hold setup; Wikimedia, Discogs and the closing maintenance go on after Finish (D-56).
    [InlineData(JobKind.Download, DataSource.MusicBrainz, JobState.Queued, true)]
    [InlineData(JobKind.Download, DataSource.MusicBrainz, JobState.Running, true)]
    [InlineData(JobKind.Import, DataSource.MusicBrainz, JobState.Queued, true)]
    [InlineData(JobKind.Import, DataSource.MusicBrainz, JobState.Running, true)]
    [InlineData(JobKind.Import, DataSource.MusicBrainz, JobState.Succeeded, false)]
    [InlineData(JobKind.Import, DataSource.MusicBrainz, JobState.Failed, false)]
    [InlineData(JobKind.Import, DataSource.MusicBrainz, JobState.Cancelled, false)]
    [InlineData(JobKind.Download, DataSource.Wikimedia, JobState.Running, false)]
    [InlineData(JobKind.Import, DataSource.Wikimedia, JobState.Queued, false)]
    [InlineData(JobKind.Download, DataSource.Discogs, JobState.Running, false)]
    [InlineData(JobKind.Import, DataSource.Discogs, JobState.Queued, false)]
    [InlineData(JobKind.Maintenance, null, JobState.Queued, false)]
    [InlineData(JobKind.Maintenance, null, JobState.Running, false)]
    [InlineData(JobKind.UpdateCheck, null, JobState.Running, false)]
    [InlineData(JobKind.Maintenance, DataSource.MusicBrainz, JobState.Running, false)]
    public void Only_an_unfinished_MusicBrainz_job_holds_the_finish(JobKind kind, DataSource? source, JobState state, bool holds) =>
        Assert.Equal(holds, SetupFinish.Holds(kind, source, state));

    [Fact]
    public void Sources_still_being_added_are_those_with_an_unfinished_job_and_no_import_yet_in_chain_order()
    {
        (JobKind, DataSource?, JobState)[] chain =
        [
            (JobKind.Download, DataSource.MusicBrainz, JobState.Succeeded), (JobKind.Import, DataSource.MusicBrainz, JobState.Succeeded),
            (JobKind.Download, DataSource.Discogs, JobState.Queued), (JobKind.Import, DataSource.Discogs, JobState.Queued),
            (JobKind.Download, DataSource.Wikimedia, JobState.Succeeded), (JobKind.Import, DataSource.Wikimedia, JobState.Running),
            (JobKind.Maintenance, null, JobState.Queued),
        ];

        Assert.Equal("data-additions-v1", DataAdditions.Version);
        Assert.Equal([DataSource.Wikimedia, DataSource.Discogs], DataAdditions.Pending(chain, [DataSource.MusicBrainz]));
        // An update of a source that is installed replaces data; nothing is missing meanwhile.
        Assert.Equal([DataSource.Discogs], DataAdditions.Pending(chain, [DataSource.MusicBrainz, DataSource.Wikimedia]));
        Assert.Empty(DataAdditions.Pending(chain, [DataSource.MusicBrainz, DataSource.Wikimedia, DataSource.Discogs]));
        Assert.Empty(DataAdditions.Pending([], []));
    }

    [Theory]
    // A job that ended, however it ended, adds nothing any more: a failed or cancelled source is not "still being added".
    [InlineData(JobState.Succeeded)]
    [InlineData(JobState.Failed)]
    [InlineData(JobState.Cancelled)]
    public void A_source_whose_jobs_all_ended_is_not_pending(JobState ended) =>
        Assert.Empty(DataAdditions.Pending([(JobKind.Download, DataSource.Discogs, ended), (JobKind.Import, DataSource.Discogs, ended)], []));

    [Theory]
    [InlineData(JobState.Queued)]
    [InlineData(JobState.Running)]
    public void One_unfinished_job_of_a_source_makes_it_pending_and_a_job_without_a_source_never_does(JobState unfinished)
    {
        Assert.Equal([DataSource.Discogs],
            DataAdditions.Pending([(JobKind.Download, DataSource.Discogs, JobState.Succeeded), (JobKind.Import, DataSource.Discogs, unfinished)], []));
        Assert.Equal([DataSource.MusicBrainz], DataAdditions.Pending([(JobKind.Download, DataSource.MusicBrainz, unfinished)], []));
        Assert.Empty(DataAdditions.Pending([(JobKind.Maintenance, null, unfinished), (JobKind.UpdateCheck, null, unfinished)], []));
        // Only downloads and imports add a source's data, and only when they name one.
        Assert.Empty(DataAdditions.Pending([(JobKind.Maintenance, DataSource.Discogs, unfinished), (JobKind.Download, null, unfinished)], []));
    }

    [Theory]
    [InlineData(JobKind.Download, JobLane.Data)]
    [InlineData(JobKind.Import, JobLane.Data)]
    [InlineData(JobKind.Maintenance, JobLane.Data)]
    [InlineData(JobKind.UpdateCheck, JobLane.Data)]
    [InlineData(JobKind.Probe, JobLane.Control)]
    [InlineData(JobKind.FirstAdmin, JobLane.Control)]
    [InlineData(JobKind.InviteAccount, JobLane.Control)]
    public void Job_lane_v1_keeps_short_control_jobs_apart_from_the_data_chain(JobKind kind, JobLane lane) =>
        Assert.Equal(lane, JobLanes.Of(kind));

    [Fact]
    public void Every_job_kind_has_a_lane() =>
        Assert.All(Enum.GetValues<JobKind>(), k => Assert.Contains(JobLanes.Of(k), Enum.GetValues<JobLane>()));

    [Fact]
    public void An_unknown_job_kind_has_no_lane() => Assert.Throws<ArgumentOutOfRangeException>(() => JobLanes.Of((JobKind)99));

    [Fact]
    public void Kinds_of_a_lane_are_listed_in_order()
    {
        Assert.Equal([JobKind.Download, JobKind.Import, JobKind.Maintenance, JobKind.UpdateCheck], JobLanes.Kinds(JobLane.Data));
        Assert.Equal([JobKind.Probe, JobKind.FirstAdmin, JobKind.InviteAccount], JobLanes.Kinds(JobLane.Control));
    }

    /// <summary>Slice 4.9: the setup's two control jobs are refused while one of their kind waits; invitations queue side by side.</summary>
    [Theory]
    [InlineData(JobKind.Probe, true)]
    [InlineData(JobKind.FirstAdmin, true)]
    [InlineData(JobKind.InviteAccount, false)]
    [InlineData(JobKind.Download, false)]
    [InlineData(JobKind.Import, false)]
    [InlineData(JobKind.Maintenance, false)]
    [InlineData(JobKind.UpdateCheck, false)]
    public void Only_the_setups_control_jobs_are_one_at_a_time(JobKind kind, bool one) => Assert.Equal(one, JobLanes.OneAtATime(kind));

    [Fact]
    public void The_setup_estimate_counts_extraction_for_musicbrainz_only_and_growth_for_all()
    {
        var demand = SetupDiskEstimate.Demand([new SourceSize(DataSource.MusicBrainz, 100), new SourceSize(DataSource.Discogs, 40)]);

        // MusicBrainz: archive + extraction (200), growth 250; Discogs: archive 40, growth 100.
        Assert.Equal(new DiskDemand(240, 350), demand);
    }

    [Fact]
    public void An_empty_selection_demands_nothing() => Assert.Equal(new DiskDemand(0, 0), SetupDiskEstimate.Demand([]));

    [Fact]
    public void The_setup_estimate_saturates_instead_of_overflowing() =>
        Assert.Equal(long.MaxValue,
            SetupDiskEstimate.Demand([new SourceSize(DataSource.Discogs, long.MaxValue / 2), new SourceSize(DataSource.Wikimedia, long.MaxValue / 2 + 10)]).Files);

    [Fact]
    public void The_wikimedia_estimate_is_one_gibibyte() => Assert.Equal(1L << 30, SetupDiskEstimate.WikimediaBytes);

    [Fact]
    public void The_setup_estimate_refuses_a_negative_size() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SetupDiskEstimate.Demand([new SourceSize(DataSource.Discogs, -1)]));
}
