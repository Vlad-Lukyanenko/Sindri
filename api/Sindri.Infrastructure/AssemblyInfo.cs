using System.Runtime.CompilerServices;

// Internal infrastructure helpers (compose generators, CLI parsers, catalog helpers)
// stay accessible to the Api web project without widening their visibility.
[assembly: InternalsVisibleTo("DevOpsTools.Api")]
[assembly: InternalsVisibleTo("Sindri.Application")]
[assembly: InternalsVisibleTo("Sindri.Tests")]
