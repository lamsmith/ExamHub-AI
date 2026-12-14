# ExamHub-AI

An AI-powered academic & IELTS assessment platform built with **ASP.NET Core 8**, **Entity Framework Core 8**, **Clean Architecture**, and **Microsoft.Extensions.AI**.

ExamHub enables tutors to upload PDF documents to automatically extract passages and generate comprehension questions, students to take timed multi-module exams with spaced-repetition mistake review, and administrators to manage platform roles and analytics.

---

## Features

### Student Portal (`/Student`)
- **Multi-Module Exam Taking**:
  - **Reading**: Split-screen layout pairing sanitized Markdown source passages with questions, page citations, countdown timer, and session auto-save restoration.
  - **Listening**: Exam-mode audio playback with scrubbing restrictions and authorized private audio streaming.
  - **Speaking**: Browser microphone recording (`MediaRecorder`), magic-byte validated audio upload, and tutor evaluation workflow (`Pending Review` until graded).
  - **General / Writing**: Multiple-choice, True/False/Not Given, short-answer, and IELTS rubric essay evaluation.
- **Results & History (`/Student/Exam/History`)**: Predicted IELTS band scoring, per-question breakdown, source document citations, and paginated attempt history with local-time formatting.
- **Mistake Vault (`/Student/MistakeVault`)**: Spaced-repetition engine (1 day → 3 days → 7 days → Mastered) that automatically captures graded incorrect answers and evaluates review attempts strictly server-side.

### Tutor Portal (`/Tutor`)
- **PDF-to-Exam AI Pipeline (`/Tutor/Document/Upload`)**: Extracts text page-by-page using **PdfPig**, generates structured questions via an OpenAI-compatible `IChatClient`, links Reading passages automatically, and supports optional Listening audio uploads.
- **Exam Review & Publishing (`/Tutor/Document/Review`)**: Inline question editing, Options JSON validation, manual question creation/deletion (with FK safety guards for answered questions), and draft/publish controls.
- **Submissions & Manual Grading (`/Tutor/Document/Submissions`)**: Review student answers, play back private speaking recordings, override scores/feedback, and preserve original submission timestamps.

### Admin Control Panel (`/Admin`)
- **System Overview (`/Admin/Dashboard`)**: Platform metrics (users, published exams, submission counts, average accuracy, Mistake Vault items).
- **Role Management**: Assign or revoke `Admin`, `Tutor`, and `Student` roles with last-administrator lockout protection.

---

## Security & Reliability Highlights

- **Least-Privilege Registration & Google OAuth 2.0**: Public email/password and Google OAuth sign-ups always assign the `Student` role (`Tutor` and `Admin` roles are granted exclusively by Admins). Google OAuth enforces verified email claims, blocks auto-linking to unconfirmed or locked-out accounts, and commits first-party `SameSite=Lax` correlation cookies cleanly across redirects.
- **Email Verification & Account Lockout**: Requires confirmed email addresses, enforces 5-attempt / 15-minute account lockout (`lockoutOnFailure: true`), and applies IP-based rate limiting (`429 Too Many Requests`) to Login, Register, ExternalLogin, and Resend endpoints.
- **IDOR & CSRF Protection**: Exam results enforce ownership (`Student` owner, `Tutor`, or `Admin`), and all state-changing POST endpoints validate antiforgery tokens with explicit request size limits.
- **XSS Mitigation**: Reading passages disable raw HTML in Markdig and strip unsafe link URI schemes (`javascript:`, `vbscript:`, `data:`); session-saved progress is strictly JSON-encoded.
- **Private File Storage & Magic-Byte Validation**: Uploaded audio files are validated by extension, MIME type, size limit, and binary header signatures (`WebM`, `MP3`, `WAV`, `OGG`, `M4A`), stored outside `wwwroot` under `App_Data/uploads/`, and served through authorized endpoints with `X-Content-Type-Options: nosniff`.
- **Proxy & Environment Hardening**: Supports `UseForwardedHeaders`, `APP_PUBLIC_BASE_URL`, `AllowedHosts` allowlisting, and fail-fast database migrations outside Development.

---

## Project Structure

```text
ExamHub/
├── ExamHub.Domain/          # Core entities (Exam, Passage, Question, ExamResult, UserAnswer, MistakeVaultItem) & enums
├── ExamHub.Infrastructure/  # EF Core DbContext, Fluent configurations, migrations, AI/PDF/Email/SpacedRepetition services
├── ExamHub.Web/             # ASP.NET Core MVC + Razor Pages (Student, Tutor, Admin, and Identity areas)
├── ExamHub.Tests/           # xUnit automated test suite
├── .env.example             # Sample environment variables for SMTP, AI & Google OAuth configuration
└── ExamHub.slnx             # Solution file
```

---

## Getting Started

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (or newer SDK targeting `net8.0`)
- SQL Server / LocalDB for persistent storage *(on macOS/Linux in `Development`, the app automatically falls back to EF Core InMemory when `(localdb)` is configured)*

### 1. Clone & Configure Environment
```bash
git clone https://github.com/lamsmith/ExamHub-AI.git
cd ExamHub-AI
cp .env.example .env
```

Edit `.env` (git-ignored) to configure outbound SMTP email verification, an optional live AI provider, and optional Google OAuth 2.0 sign-in:

```dotenv
# SMTP Email Configuration (e.g., Gmail with 16-char App Password, Brevo, SendGrid)
SMTP_HOST=smtp.gmail.com
SMTP_PORT=587
SMTP_USER=your-email@gmail.com
SMTP_PASS=your-app-password
SMTP_FROM=your-email@gmail.com
SMTP_FROM_NAME=ExamHub Platform
SMTP_ENABLE_SSL=true

# Optional public URL when running behind a reverse proxy
APP_PUBLIC_BASE_URL=

# Optional OpenAI-compatible AI endpoint (falls back to DevelopmentChatClient in Development when unset)
OPENAI_API_KEY=
AI_ENDPOINT=https://api.openai.com/v1/chat/completions
AI_MODEL=gpt-4o-mini

# Optional Google OAuth 2.0 Sign-In (Authorized redirect URI: {BASE_URL}/signin-google)
GOOGLE_CLIENT_ID=
GOOGLE_CLIENT_SECRET=
```

> Real OS environment variables always take precedence over `.env`, which in turn takes precedence over `appsettings.json`.
>
> **Google OAuth Setup (Optional):** Create an OAuth 2.0 **Web application** Client ID in Google Cloud Console, add `http://localhost:5188/signin-google` (or `https://<your-domain>/signin-google` in production) under **Authorized redirect URIs**, and set `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` in `.env`. When unset, the Google sign-in button is hidden automatically.

### 2. Run the Application
```bash
dotnet build ExamHub.slnx
dotnet run --project ExamHub.Web --urls http://localhost:5188
```

Open `http://localhost:5188` in your browser.

### 3. Development Demo Accounts
In the `Development` environment only, `DbInitializer` seeds roles, sample exams across all 4 modules, and demo accounts:

| Role    | Email                   | Password      |
|---------|-------------------------|---------------|
| Admin   | `admin@examhub.local`   | `Admin123!`   |
| Tutor   | `tutor@examhub.local`   | `Tutor123!`   |
| Student | `student@examhub.local` | `Student123!` |

*(Demo accounts and the demo login banner are disabled outside `Development`.)*

---

## Database Migrations (SQL Server)

For production or SQL Server environments, update `ConnectionStrings:DefaultConnection` in `ExamHub.Web/appsettings.json` (or set `ConnectionStrings__DefaultConnection` in your environment) and apply migrations:

```bash
dotnet ef database update --project ExamHub.Infrastructure --startup-project ExamHub.Web
```

Migrations are also applied automatically on startup when using a relational database provider.

---

## Running Tests

```bash
dotnet test ExamHub.slnx
```

Covers draft exam submission rejection, speaking pending-review isolation, large-exam `decimal(10, 2)` precision, regrade timestamp preservation, spaced-repetition due-date enforcement, binary magic-byte audio upload validation, and Google OAuth `ExternalLogin` flows (verified-email student creation, existing confirmed account linking, non-student `/Student` redirect guard, unconfirmed account takeover prevention, and unconfigured provider handling).
