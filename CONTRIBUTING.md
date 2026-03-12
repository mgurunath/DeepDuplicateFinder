# Contributing to DeepSearch

Thank you for your interest in contributing to DeepSearch. This document explains how to get involved, set up your development environment, and submit changes.

---

## Table of Contents

- [Code of Conduct](#code-of-conduct)
- [How to Contribute](#how-to-contribute)
- [Development Setup](#development-setup)
- [Project Structure](#project-structure)
- [Code Style](#code-style)
- [Commit Message Format](#commit-message-format)
- [Pull Request Process](#pull-request-process)
- [Good First Issues](#good-first-issues)
- [Governance](#governance)

---

## Code of Conduct

This project follows the [Contributor Covenant Code of Conduct](CODE_OF_CONDUCT.md). By participating, you agree to uphold these standards. Please report unacceptable behavior to the maintainers.

---

## How to Contribute

### Reporting Bugs

1. Check the [existing issues](https://github.com/mgurunath/DeepDuplicateFinder/issues) to avoid duplicates
2. Open a new issue with:
   - A clear, descriptive title
   - Steps to reproduce the problem
   - Expected behavior vs. actual behavior
   - Your environment (OS version, .NET version, Node.js version)
   - Relevant log output or screenshots

### Suggesting Features

1. Open a [GitHub Issue](https://github.com/mgurunath/DeepDuplicateFinder/issues) with the "feature request" label
2. Describe the use case and why it matters
3. Reference the [ROADMAP.md](ROADMAP.md) if your suggestion relates to a planned feature

### Submitting Code

1. Fork the repository
2. Create a feature branch from `main`
3. Make your changes
4. Write or update tests as needed
5. Ensure your code follows the style guidelines below
6. Submit a pull request

---

## Development Setup

### Prerequisites

| Tool       | Version | Purpose                    |
|------------|---------|----------------------------|
| .NET SDK   | 8.0+    | Backend service            |
| Node.js    | 20+     | Frontend build tooling     |
| npm        | 10+     | Package management         |
| Ollama     | Latest  | AI features (optional)     |
| FFmpeg     | Latest  | Video overlap detection (optional) |

### Backend (DeepDupService)

```bash
cd DeepDupService
dotnet restore
dotnet build
dotnet run
```

The API server starts on `http://localhost:5178`. Verify it is running:

```bash
curl http://localhost:5178/api/health
```

Expected response: `{"ok": true, "version": "..."}`

### Frontend (WebUI)

```bash
cd DeepDuplicateFinder/WebUI
npm install
npm run dev
```

The development server starts on `http://localhost:5173` with hot module replacement.

### Desktop Client (WinUI 3)

The desktop client requires Visual Studio 2022 with the Windows App SDK workload. Open `DeepDuplicateFinder.sln` in Visual Studio and build the `DeepDuplicateFinder` project.

### Running with AI Features

Install and start Ollama, then pull a model:

```bash
ollama serve
ollama pull llama3.2
```

DeepSearch auto-detects Ollama on `http://localhost:11434`.

---

## Project Structure

```
DeepDupService/          # Backend -- ASP.NET Core REST API
DeepDuplicateFinder/     # Desktop client -- WinUI 3
DeepDuplicateFinder/WebUI/  # Frontend -- React 19 + Vite 7
docs/                    # Documentation (API reference, OpenAPI spec)
demo/                    # Screenshots and recordings
```

See [ARCHITECTURE.md](ARCHITECTURE.md) for detailed design documentation.

---

## Code Style

### C# (Backend)

- Follow the standard [.NET coding conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions)
- Use `var` when the type is obvious from the right side of the assignment
- Prefer `async/await` over synchronous blocking calls
- Keep methods focused -- if a method exceeds 50 lines, consider extracting sub-methods
- Use XML doc comments for public API methods

### JavaScript/JSX (Frontend)

- Use functional components with hooks (no class components)
- Follow the existing ESLint configuration (`eslint.config.js`)
- Use descriptive variable and function names
- Keep components focused on a single responsibility
- Co-locate styles with components using Tailwind utility classes

### General

- No tabs -- use spaces (4 for C#, 2 for JS/JSX)
- End files with a newline
- Remove trailing whitespace
- Keep line length reasonable (120 characters as a soft guideline)

---

## Commit Message Format

Use clear, descriptive commit messages. Follow this convention:

```
<type>(<scope>): <short description>

<optional longer description>
```

### Types

| Type       | When to Use                                |
|------------|--------------------------------------------|
| `feat`     | A new feature                              |
| `fix`      | A bug fix                                  |
| `docs`     | Documentation changes only                 |
| `style`    | Formatting, missing semicolons, etc.       |
| `refactor` | Code change that neither fixes nor adds    |
| `perf`     | Performance improvement                    |
| `test`     | Adding or updating tests                   |
| `chore`    | Build process, dependency updates, etc.    |

### Scopes

| Scope        | What it Covers                        |
|--------------|---------------------------------------|
| `api`        | Backend API endpoints                 |
| `scan`       | Scan engine and indexing              |
| `ui`         | Web UI (React)                        |
| `desktop`    | WinUI 3 desktop client               |
| `ai`         | Intelligence/LLM features            |
| `db`         | Database schema or queries            |
| `docs`       | Documentation                        |

### Examples

```
feat(api): add video overlap detection endpoint
fix(scan): prevent crash when encountering symlink loops
docs(api): add request/response examples for search endpoint
refactor(ui): extract SearchBar into standalone component
```

---

## Pull Request Process

1. **Branch naming**: Use `feature/`, `fix/`, or `docs/` prefixes (e.g., `feature/incremental-rescan`, `fix/cpu-governor-cap`)
2. **One concern per PR**: Keep pull requests focused on a single change. Large PRs are harder to review.
3. **Description**: Explain what your PR does, why it is needed, and how to test it
4. **Tests**: Add or update tests for any behavioral changes
5. **Build check**: Ensure `dotnet build` and `npm run build` succeed without errors
6. **Lint check**: Run `npm run lint` for frontend changes
7. **Review**: A maintainer will review your PR. Be responsive to feedback.
8. **Merge**: Once approved, a maintainer will merge your PR.

### PR Template

When opening a PR, include:

- **What**: Brief description of the change
- **Why**: The problem this solves or the feature this adds
- **How**: Technical approach taken
- **Testing**: How you verified the change works
- **Screenshots**: If the change affects the UI

---

## Good First Issues

New to the project? Look for issues labeled [`good first issue`](https://github.com/mgurunath/DeepDuplicateFinder/issues?q=label%3A%22good+first+issue%22) on GitHub. These are specifically selected to be approachable for new contributors.

Good areas to start:

- **Documentation improvements** -- fix typos, add examples, clarify explanations
- **UI polish** -- improve styling, fix layout issues, add loading states
- **Test coverage** -- write unit tests for existing backend functionality
- **Error messages** -- improve error messages for common failure scenarios
- **Accessibility** -- add ARIA labels, keyboard navigation, screen reader support to the web UI

---

## Governance

DeepSearch is maintained by **JaitraLabs**. The project follows a benevolent dictator model:

- **Maintainer**: JaitraLabs has final say on project direction, feature prioritization, and merge decisions
- **Contributors**: Anyone can contribute. Consistent, high-quality contributors may be invited to become collaborators with direct commit access
- **Decision making**: For significant changes, open an issue for discussion before writing code. This saves everyone time by ensuring alignment before effort is invested

---

## Questions?

If anything in this guide is unclear, open an issue or start a discussion on the repository. We want contributing to be straightforward.

---

Copyright 2026 JaitraLabs. Licensed under Apache 2.0.
