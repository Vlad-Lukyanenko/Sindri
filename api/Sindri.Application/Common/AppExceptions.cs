namespace Sindri.Application.Common;

// Small, transport-agnostic error vocabulary so handlers can signal expected
// outcomes without depending on ASP.NET status codes. Sindri.Api maps these to
// the exact HTTP responses it has always returned.

public sealed class NotFoundException(string message) : Exception(message);

public sealed class BadRequestException(string message) : Exception(message);

public sealed class ConflictException(string message) : Exception(message);

public sealed class ForbiddenException(string message) : Exception(message);

public sealed class UpstreamException(string message) : Exception(message);