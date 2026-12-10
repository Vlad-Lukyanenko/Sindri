// Domain layer types are available project-wide so Infrastructure code keeps compiling
// without per-file `using` churn after the entities/enums/models/abstractions moved into
// Sindri.Core.
global using Sindri.Core.Abstractions;
global using Sindri.Core.Entities;
global using Sindri.Core.Enums;
global using Sindri.Core.Models;

// Reproduce the ASP.NET Core implicit usings that the Web SDK normally injects, since this
// is a plain class library yet the moved services still use configuration, logging, options,
// DI, caching and Data Protection abstractions.
global using Microsoft.AspNetCore.Builder;
global using Microsoft.AspNetCore.DataProtection;
global using Microsoft.AspNetCore.Hosting;
global using Microsoft.AspNetCore.Http;
global using Microsoft.AspNetCore.Routing;
global using Microsoft.Extensions.Caching.Memory;
global using Microsoft.Extensions.Configuration;
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.Hosting;
global using Microsoft.Extensions.Logging;
global using Microsoft.Extensions.Options;