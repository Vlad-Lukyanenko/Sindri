// Domain layer types are available project-wide so existing feature code keeps
// compiling without per-file `using` churn after the entities/enums/models/abstractions
// moved into Sindri.Core.
global using Sindri.Core.Abstractions;
global using Sindri.Core.Entities;
global using Sindri.Core.Enums;
global using Sindri.Core.Models;

// Infrastructure layer types (PostgreSQL/EF, SSH, Docker parsers/generators, security,
// alerts, backups and networking) are available to feature code after Phase 2 moved
// all I/O out of the Api project.
global using Sindri.Infrastructure.Alerts;
global using Sindri.Infrastructure.Backups;
global using Sindri.Infrastructure.Docker;
global using Sindri.Infrastructure.Email;
global using Sindri.Infrastructure.Networking;
global using Sindri.Infrastructure.Persistence;
global using Sindri.Infrastructure.Security;
global using Sindri.Infrastructure.Ssh;

// Application layer types (handlers, guards, DTOs and background jobs) are available
// project-wide so the transport layer stays thin and compiles without per-file using churn.
global using Sindri.Application.Common;
global using Sindri.Application.Features.Alerts;
global using Sindri.Application.Features.Apps;
global using Sindri.Application.Features.Audit;
global using Sindri.Application.Features.Auth;
global using Sindri.Application.Features.Backups;
global using Sindri.Application.Features.Overview;
global using Sindri.Application.Features.Servers;
global using Sindri.Application.Features.Services;
global using Sindri.Application.BackgroundJobs;