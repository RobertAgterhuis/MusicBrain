using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sonstellation.Application.Ports;

namespace Sonstellation.Infrastructure.Personal;

public static class PersonalServiceCollectionExtensions
{
    /// <summary>The personal layer's context for the migrator (Ingest): no session guard, it only applies migrations.</summary>
    public static IServiceCollection AddPersonalDbContext(this IServiceCollection services) =>
        services.AddDbContext<PersonalDbContext>((sp, o) =>
            PersonalDbContext.Configure(o, sp.GetRequiredService<NpgsqlDataSource>()));

    /// <summary>FR-090 / NFR-05: personal stores, all behind <see cref="PersonalSession"/>.</summary>
    public static IServiceCollection AddSonstellationPersonal(this IServiceCollection services)
    {
        // Guarded: every command outside PersonalSession throws (the login itself bypasses row-level security).
        services.AddSingleton<PersonalSessionGuard>();
        services.AddDbContext<PersonalDbContext>((sp, o) =>
        {
            PersonalDbContext.Configure(o, sp.GetRequiredService<NpgsqlDataSource>());
            o.AddInterceptors(sp.GetRequiredService<PersonalSessionGuard>());
        });
        services.AddScoped<PersonalSession>();
        services.AddScoped<IPersonalAccountStore, PostgresPersonalAccountStore>();
        services.AddScoped<IPersonalMapStore, PostgresPersonalMapStore>();
        services.AddScoped<IPersonalNoteStore, PostgresPersonalNoteStore>();
        services.AddScoped<IPersonalMarkStore, PostgresPersonalMarkStore>();
        services.AddScoped<IPersonalDataStore, PostgresPersonalDataStore>();
        services.AddScoped<IPersonalConsentStore, PostgresPersonalConsentStore>();
        services.AddScoped<IPersonalNarrationStore, PostgresPersonalNarrationStore>();
        // D-57: a user's own AI key. Needs Data Protection (registered with the admin schema, which holds the key ring).
        services.AddScoped<IOwnAiStore, PostgresOwnAiStore>();
        services.AddScoped<ICallerAiKey, PostgresCallerAiKey>();
        return services;
    }
}
