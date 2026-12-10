# SindriLab

SindriLab is a personal, self-hosted DevOps tool for managing Linux VMs agentlessly over SSH: Docker containers, app deployments, Caddy HTTPS, server hardening, and monitoring. Backend: ASP.NET Core (.NET 10) + SQLite. Frontend: React + Vite.

## Supported Platforms & Requirements

Target servers (the VMs SindriLab manages):

| | |
|---|---|
| **Supported OS** | Ubuntu 22.04 LTS and Ubuntu 24.04 LTS |
| **Architecture** | x86_64 and ARM64 |
| **Access** | SSH key authentication as `root` or a user with passwordless `sudo` |
| **Untested** | Other Ubuntu versions and Debian-based distributions. Setup is allowed but not guaranteed. |
| **Not supported** | Windows and non-Debian Linux (RHEL, CentOS, Fedora, Alpine, Arch, etc.) |

Base Setup (Docker, swap, UFW, Caddy) and server hardening rely on `apt`, `systemd`, `ufw`, `fail2ban`, and bash scripts. SindriLab detects the OS on **Test Connection** and refuses to run Base Setup on unsupported systems.

## Installation

See [DEPLOY.md](DEPLOY.md) for deployment instructions.
