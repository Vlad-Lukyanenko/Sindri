using System.Net;

namespace Sindri.Application.Features.Auth;

public static class AuthEmailTemplates
{
    public static (string Subject, string HtmlBody) BuildEmailConfirmation(string confirmUrl)
    {
        var safeUrl = WebUtility.HtmlEncode(confirmUrl);
        var subject = "Confirm your SindriLab account";
        var html = $"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1.0" />
              <title>{subject}</title>
            </head>
            <body style="margin:0;padding:0;background-color:#020617;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;color:#e2e8f0;">
              <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="background-color:#020617;padding:40px 16px;">
                <tr>
                  <td align="center">
                    <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="max-width:520px;background-color:#0f172a;border:1px solid #1e293b;border-radius:12px;overflow:hidden;">
                      <tr>
                        <td style="padding:28px 32px 16px;border-bottom:1px solid #1e293b;">
                          <div style="font-size:18px;font-weight:700;color:#f8fafc;letter-spacing:-0.02em;">SindriLab</div>
                          <div style="font-size:12px;color:#94a3b8;margin-top:2px;">Infrastructure Forge</div>
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:28px 32px;">
                          <h1 style="margin:0 0 12px;font-size:20px;font-weight:600;color:#f8fafc;">Confirm your email address</h1>
                          <p style="margin:0 0 24px;font-size:14px;line-height:1.6;color:#cbd5e1;">
                            Thanks for creating your SindriLab account. Click the button below to verify your email address and activate your account. This link expires in 24 hours.
                          </p>
                          <table role="presentation" cellspacing="0" cellpadding="0" style="margin:0 0 24px;">
                            <tr>
                              <td style="border-radius:8px;background-color:#4f46e5;">
                                <a href="{safeUrl}" target="_blank" style="display:inline-block;padding:12px 24px;font-size:14px;font-weight:600;color:#ffffff;text-decoration:none;">
                                  Confirm Email
                                </a>
                              </td>
                            </tr>
                          </table>
                          <p style="margin:0 0 8px;font-size:12px;color:#94a3b8;">
                            If the button doesn&rsquo;t work, copy and paste this link into your browser:
                          </p>
                          <p style="margin:0;font-size:12px;word-break:break-all;color:#818cf8;">
                            <a href="{safeUrl}" style="color:#818cf8;text-decoration:underline;">{safeUrl}</a>
                          </p>
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:16px 32px;background-color:#0b1220;border-top:1px solid #1e293b;font-size:11px;color:#64748b;">
                          If you didn&rsquo;t request this email, you can safely ignore it.
                        </td>
                      </tr>
                    </table>
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;

        return (subject, html);
    }

    public static (string Subject, string HtmlBody) BuildPasswordReset(string resetUrl)
    {
        var safeUrl = WebUtility.HtmlEncode(resetUrl);
        var subject = "Reset your SindriLab password";
        var html = $"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1.0" />
              <title>{subject}</title>
            </head>
            <body style="margin:0;padding:0;background-color:#020617;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;color:#e2e8f0;">
              <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="background-color:#020617;padding:40px 16px;">
                <tr>
                  <td align="center">
                    <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="max-width:520px;background-color:#0f172a;border:1px solid #1e293b;border-radius:12px;overflow:hidden;">
                      <tr>
                        <td style="padding:28px 32px 16px;border-bottom:1px solid #1e293b;">
                          <div style="font-size:18px;font-weight:700;color:#f8fafc;letter-spacing:-0.02em;">SindriLab</div>
                          <div style="font-size:12px;color:#94a3b8;margin-top:2px;">Infrastructure Forge</div>
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:28px 32px;">
                          <h1 style="margin:0 0 12px;font-size:20px;font-weight:600;color:#f8fafc;">Reset your password</h1>
                          <p style="margin:0 0 24px;font-size:14px;line-height:1.6;color:#cbd5e1;">
                            We received a request to reset the password for your SindriLab account. Click the button below to choose a new password. This link expires in 1 hour.
                          </p>
                          <table role="presentation" cellspacing="0" cellpadding="0" style="margin:0 0 24px;">
                            <tr>
                              <td style="border-radius:8px;background-color:#4f46e5;">
                                <a href="{safeUrl}" target="_blank" style="display:inline-block;padding:12px 24px;font-size:14px;font-weight:600;color:#ffffff;text-decoration:none;">
                                  Reset Password
                                </a>
                              </td>
                            </tr>
                          </table>
                          <p style="margin:0 0 8px;font-size:12px;color:#94a3b8;">
                            If the button doesn&rsquo;t work, copy and paste this link into your browser:
                          </p>
                          <p style="margin:0;font-size:12px;word-break:break-all;color:#818cf8;">
                            <a href="{safeUrl}" style="color:#818cf8;text-decoration:underline;">{safeUrl}</a>
                          </p>
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:16px 32px;background-color:#0b1220;border-top:1px solid #1e293b;font-size:11px;color:#64748b;">
                          If you didn&rsquo;t request a password reset, you can safely ignore this email.
                        </td>
                      </tr>
                    </table>
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;

        return (subject, html);
    }
}
