// Domain layer types are available project-wide so feature code keeps compiling
// without per-file `using` churn after the entities/enums/models/abstractions
// moved into Sindri.Core.
global using Sindri.Core.Abstractions;
global using Sindri.Core.Entities;
global using Sindri.Core.Enums;
global using Sindri.Core.Models;

// Infrastructure layer types (PostgreSQL/EF, SSH, Docker parsers/generators, security,
// alerts, backups and networking) are available to feature code after the I/O was
// moved out of the Api and Application projects into Sindri.Infrastructure.
global using Sindri.Infrastructure.Alerts;
global using Sindri.Infrastructure.Backups;
global using Sindri.Infrastructure.Docker;
global using Sindri.Infrastructure.Email;
global using Sindri.Infrastructure.Networking;
global using Sindri.Infrastructure.Persistence;
global using Sindri.Infrastructure.Security;
global using Sindri.Infrastructure.Ssh;

// Reproduce the generic Microsoft.Extensions.* implicit usings the Web SDK normally
// injects, since this is a plain class library but the moved use-case/handler code
// still uses configuration, logging, DI, caching, options, hosting and HTTP-client
// abstractions. This does NOT import any ASP.NET HTTP/SignalR types.
global using Microsoft.Extensions.Caching.Memory;
global using Microsoft.Extensions.Configuration;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.Hosting;
global using Microsoft.Extensions.Http;
global using Microsoft.Extensions.Logging;
global using Microsoft.Extensions.Options;