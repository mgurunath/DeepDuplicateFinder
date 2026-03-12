# Security Policy

## Privacy Model

DeepSearch is a local-first application. The security model is built on these guarantees:

1. **No network egress.** The service binds to `127.0.0.1:5178`. No data is sent to external servers. No telemetry, no analytics, no crash reporting leaves the machine.

2. **No cloud accounts.** DeepSearch does not require sign-up, login, or any form of cloud authentication.

3. **Local AI only.** When AI features are enabled, DeepSearch connects to Ollama on `localhost:11434`. Ollama runs models locally on your hardware. No file data is sent to cloud AI services.

4. **No file uploads.** File content is only read for local hashing (SHA-256) and local AI analysis. Files are never copied, uploaded, or transmitted.

5. **Single-user model.** The service does not implement authentication because it only accepts connections from localhost. If you run DeepSearch, you are the only user.

## Supported Versions

| Version | Supported |
|---------|-----------|
| 1.x     | Yes       |
| < 1.0   | No        |

## Reporting a Vulnerability

If you discover a security vulnerability in DeepSearch, please report it responsibly:

1. **Do not** open a public GitHub issue for security vulnerabilities
2. Email the maintainer at the address listed in the repository's GitHub profile
3. Include a description of the vulnerability, steps to reproduce, and potential impact
4. You will receive an acknowledgment within 48 hours
5. A fix will be developed and released as quickly as possible

## Threat Model

### In Scope

- **Local privilege escalation** -- vulnerabilities that allow a process on the same machine to gain unauthorized access through the DeepSearch API
- **Path traversal** -- API endpoints that could be tricked into reading or modifying files outside watched folders
- **SQL injection** -- malicious input that could corrupt the SQLite database
- **Denial of service** -- inputs that crash the service or cause excessive resource consumption

### Out of Scope

- **Network attacks** -- the service only binds to localhost. Network-based attacks require prior local access
- **Physical access** -- if an attacker has physical access to the machine, DeepSearch is not the primary concern
- **Ollama vulnerabilities** -- security issues in Ollama itself should be reported to the Ollama project

## Security Practices

- All database queries use parameterized statements via Dapper (no string concatenation)
- File operations validate paths against registered root folders
- The CPU governor prevents resource exhaustion during scanning
- The privacy vault provides optional PIN-protected stealth mode for sensitive operations
- No secrets, tokens, or credentials are stored by the application

---

Copyright 2026 JaitraLabs. Licensed under Apache 2.0.
