using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using ArchUnitNET.Fluent.Conditions;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnit;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using ArchModel = ArchUnitNET.Domain.Architecture;

namespace Sonstellation.Architecture.Tests;

// ADR 0001 / kit rule 13: the module and layer boundaries are executable. A failing rule names the offending type.
public sealed class ArchitectureRules
{
    private static readonly System.Reflection.Assembly DomainAssembly = typeof(Domain.Common.Mbid).Assembly;
    private static readonly System.Reflection.Assembly ApplicationAssembly = typeof(Application.Ports.IGraphReadModel).Assembly;
    private static readonly System.Reflection.Assembly InfrastructureAssembly = typeof(Infrastructure.Platform.GuidV7IdGenerator).Assembly;
    private static readonly System.Reflection.Assembly ApiAssembly = typeof(Api.Endpoints.ApiAssemblyMarker).Assembly;

    private static readonly ArchModel Model = new ArchLoader()
        .LoadAssemblies(DomainAssembly, ApplicationAssembly, InfrastructureAssembly, ApiAssembly)
        .Build();

    private static readonly IObjectProvider<IType> DomainLayer = Types().That().ResideInAssembly(DomainAssembly).As("Domain");
    private static readonly IObjectProvider<IType> ApplicationLayer = Types().That().ResideInAssembly(ApplicationAssembly).As("Application");
    private static readonly IObjectProvider<IType> InfrastructureLayer = Types().That().ResideInAssembly(InfrastructureAssembly).As("Infrastructure");
    private static readonly IObjectProvider<IType> ApiLayer = Types().That().ResideInAssembly(ApiAssembly).As("Api");

    [Fact]
    public void Rule1_domain_depends_on_no_other_layer() =>
        Types().That().Are(DomainLayer).Should().NotDependOnAny(ApplicationLayer).AndShould().NotDependOnAny(InfrastructureLayer)
            .AndShould().NotDependOnAny(ApiLayer).Check(Model);

    [Fact]
    public void Rule2_application_does_not_depend_on_adapters_or_hosts() =>
        Types().That().Are(ApplicationLayer).Should().NotDependOnAny(InfrastructureLayer).AndShould().NotDependOnAny(ApiLayer).Check(Model);

    [Fact]
    public void Rule3_infrastructure_does_not_depend_on_the_api_host() =>
        Types().That().Are(InfrastructureLayer).Should().NotDependOnAny(ApiLayer).Check(Model);

    [Fact]
    public void Rule4_the_source_graph_never_depends_on_the_personal_layer() =>
        Types().That().ResideInNamespace("Sonstellation.Domain.Catalog").Should()
            .NotDependOnAny(Types().That().ResideInNamespace("Sonstellation.Domain.Personal")).Check(Model);

    /// <summary>FR-093: no code path writes a personal link (or any personal row) into <c>catalog</c>, and the catalog adapters never read <c>personal</c>.</summary>
    [Fact]
    public void Rule4b_personal_and_catalog_adapters_never_reach_each_other() =>
        Types().That().ResideInNamespace("Sonstellation.Infrastructure.Personal").Should()
            .NotDependOnAny(Types().That().ResideInNamespace("Sonstellation.Infrastructure.Catalog"))
            .AndShould().NotDependOnAny(Types().That().ResideInNamespace("Sonstellation.Infrastructure.Ingest"))
            .Check(Model);

    [Fact]
    public void Rule4c_catalog_adapters_never_depend_on_the_personal_layer() =>
        // Composition roots (the ingest host registers every schema to migrate it) are wiring, not data access.
        Types().That().ResideInNamespace("Sonstellation.Infrastructure.Catalog").Or().ResideInNamespace("Sonstellation.Infrastructure.Ingest")
            .And().DoNotHaveNameEndingWith("ServiceCollectionExtensions")
            .Should().NotDependOnAny(Types().That().ResideInNamespace("Sonstellation.Infrastructure.Personal"))
            .AndShould().NotDependOnAny(Types().That().ResideInNamespace("Sonstellation.Domain.Personal"))
            .Check(Model);

    [Fact]
    public void Rule5_no_hidden_clock_outside_adapters() =>
        CoreLayers().Should().FollowCustomCondition(NotCalling("the system clock",
            "System.DateTime::get_Now", "System.DateTime::get_UtcNow", "System.DateTime::get_Today",
            "System.DateTimeOffset::get_Now", "System.DateTimeOffset::get_UtcNow")).Check(Model);

    [Fact]
    public void Rule6_no_hidden_randomness_outside_adapters() =>
        CoreLayers().Should().FollowCustomCondition(new SimpleCondition<IType>(
            type => !type.Dependencies.Any(d => d.Target.FullName is "System.Random" or "System.Security.Cryptography.RandomNumberGenerator"),
            "not use System.Random", "uses System.Random")).Check(Model);

    [Fact]
    public void Rule7_new_ids_come_from_the_id_generator() =>
        CoreLayers().Should().FollowCustomCondition(NotCalling("a GUID factory", "System.Guid::NewGuid", "System.Guid::CreateVersion7")).Check(Model);

    [Fact]
    public void Rule8_only_the_ingest_host_writes_the_catalog() =>
        Types().That().Are(ApiLayer).Should()
            .NotDependOnAny(Types().That().ResideInNamespaceMatching(@"^Sonstellation\.Infrastructure\.Ingest(\..*)?$"))
            .Check(Model);

    // Clock, randomness and id creation are only allowed in Infrastructure adapters behind ports (brief §7).
    private static GivenTypesConjunction CoreLayers() => Types().That().Are(DomainLayer).Or().Are(ApplicationLayer).Or().Are(ApiLayer);

    // ArchUnitNET's MethodMembers() only sees loaded assemblies, so BCL calls are matched on the call dependencies themselves.
    private static SimpleCondition<IType> NotCalling(string what, params string[] bannedMembers) => new(
        type => !type.Dependencies.OfType<MethodCallDependency>()
            .Any(d => bannedMembers.Any(b => d.TargetMember.FullName.Contains(b, StringComparison.Ordinal))),
        $"not call {what}",
        $"calls {what}");
}
