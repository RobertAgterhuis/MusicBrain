using Npgsql;
using Testcontainers.PostgreSql;

namespace Sonstellation.Integration.Tests;

/// <summary>
/// Proves the throwaway-database path (CLAUDE.md working rules; ADR 0002): a fresh PostgreSQL 19 per run, with the extensions search
/// needs (ADR 0003). Needs Docker; CI runs it in the integration job.
/// </summary>
[Trait("Category", "Docker")]
public sealed class PostgresContainerTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:19.0@sha256:4ea94de574c17f0372722806c949757050fbb1cd7648410fe45d6bba275cc00e").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Fresh_postgres_19_has_the_search_extensions_available()
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "CREATE EXTENSION IF NOT EXISTS pg_trgm; CREATE EXTENSION IF NOT EXISTS unaccent; "
            + "SELECT current_setting('server_version_num')::int / 10000, similarity('Kings X', 'King''s X') > 0.3;", connection);
        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(19, reader.GetInt32(0));
        Assert.True(reader.GetBoolean(1));
    }
}
