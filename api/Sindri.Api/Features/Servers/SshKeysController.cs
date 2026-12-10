using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DevOpsTools.Api.Features.Servers;

[Authorize]
[ApiController]
[Route("api/ssh-keys")]
public class SshKeysController(IAuditService audit) : ControllerBase
{
    [HttpPost("generate")]
    public async Task<ActionResult<GenerateSshKeyResponse>> Generate([FromBody] GenerateSshKeyRequest request)
    {
        var key = SshKeyService.GenerateEd25519(request.Name ?? "server");

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Server,
            AuditActions.SshKeyGenerated,
            AuditTargetTypes.Server,
            null,
            request.Name,
            $"{key.KeyType} {key.Fingerprint}"));

        Response.Headers.CacheControl = "no-store";
        return new GenerateSshKeyResponse(key.KeyType, key.Fingerprint, key.PublicKey, key.PrivateKey);
    }
}
