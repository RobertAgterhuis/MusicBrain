using Sonstellation.Application.Ports;
using Sonstellation.Infrastructure.Observability;
using Sonstellation.Infrastructure.Platform;

// Ingest host (ADR 0014). Phase 0: hosting, observability and injected platform services only.
// Pipelines (MusicBrainz dump → staging → diff → apply, ImportRun state machine, Quartz.NET schedules) arrive in Phase 1.
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSonstellationObservability(builder.Configuration, "sonstellation-ingest");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IIdGenerator, GuidV7IdGenerator>();

var host = builder.Build();
host.Run();
