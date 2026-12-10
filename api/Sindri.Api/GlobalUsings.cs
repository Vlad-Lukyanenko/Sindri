// Domain layer types are available project-wide so existing feature code keeps
// compiling without per-file `using` churn after the entities/enums/models/abstractions
// moved into Sindri.Core.
global using Sindri.Core.Abstractions;
global using Sindri.Core.Entities;
global using Sindri.Core.Enums;
global using Sindri.Core.Models;