<div align="center">

# 🚀 ORBIT

### Connecting Education, People & Opportunities

A bilingual educational platform that connects **students, teachers, and schools** in one digital ecosystem.

![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![ASP.NET Core MVC](https://img.shields.io/badge/ASP.NET%20Core-MVC-0B7A75)
![SQL Server](https://img.shields.io/badge/SQL%20Server-Database-CC2927)
![Status](https://img.shields.io/badge/Status-Under%20Development-F2A900)

[Overview](#-project-overview) · [Features](#-key-features) · [Technologies](#-technologies-used) · [Architecture](#-system-architecture) · [Files](#-project-files) · [Getting Started](#-getting-started)

</div>

---

## 🌟 Project Overview

ORBIT brings learning, teaching, school management, and teacher recruitment together. Each role has its own workspace, and every page works in Arabic (RTL) and English (LTR), with dark and light modes.

> **Our mission:** Empowering students to learn, teachers to grow, and schools to discover talent, all in one ORBIT.

## ✨ Key Features

| Role | What ORBIT offers |
|---|---|
| 🎓 **Students** | School and independent channels, lessons, assignments, meetings, an interactive lab, and a book exchange |
| 👨‍🏫 **Teachers** | Professional portfolio, lesson workspace with Word and PowerPoint export, educational channels, meetings, reports, and job opportunities |
| 🏫 **Schools** | Academic years, classes, subjects, timetables, student promotion, academic monitoring, teacher recruitment, and reports |
| 🛡️ **Administrators** | School application review, account management, content moderation, subscriptions, and AI settings |

**AI assistance (experimental):** lesson preparation for teachers and a guided tutor for students, based on approved curriculum sources.

## 🛠 Technologies Used

| Area | Technologies |
|---|---|
| **Backend** | C#, .NET 10, ASP.NET Core MVC, ASP.NET Core Identity |
| **Data** | SQL Server, Entity Framework Core 10 (Code First migrations) |
| **Frontend** | Razor views, JavaScript, CSS with a shared design system |
| **AI** | Ollama for local models, with retrieval from curriculum sources |
| **Documents** | Open XML SDK for Word, Excel, and PowerPoint; LibreOffice for PDF; PdfPig and Tesseract OCR for reading PDFs |

## 🏗 System Architecture

```mermaid
flowchart LR
    U["Students · Teachers<br/>Schools · Administrators"] --> W["Orbit.Web<br/>ASP.NET Core MVC"]
    W --> D[("SQL Server<br/>EF Core")]
    W --> A["Orbit.Ai<br/>Retrieval and AI engine"]
    A --> O["Ollama<br/>Local models"]
```

| Folder | Purpose |
|---|---|
| [`ORBIT-MVC/Orbit.Web`](ORBIT-MVC/Orbit.Web) | Web application: controllers, views, data model, and migrations |
| [`ORBIT-MVC/Orbit.Ai`](ORBIT-MVC/Orbit.Ai) | AI engine: curriculum reading, search, and answers with sources |
| [`ORBIT-MVC/tests`](ORBIT-MVC/tests) | Automated checks |
| [`ORBIT-MVC/docs`](ORBIT-MVC/docs) | Technical documentation and the project files below |
| [`ORBIT-Database`](ORBIT-Database) | SQL scripts, [ER diagram](ORBIT-Database/diagrams/ER-Diagram.md), and [schema diagram](ORBIT-Database/diagrams/Schema-Diagram.md) |

## 📄 Project files

| File | What is inside | Download |
|---|---|---|
| **Documentation** (Word) | Requirements, system design, database diagrams, testing and user guide | [ORBIT-Project-Documentation.docx](ORBIT-MVC/docs/ORBIT-Project-Documentation.docx?raw=true) |
| **Presentation** (PDF) | 8 slides that explain the idea, the main features and the business model | [ORBIT-Project-Presentation.pdf](ORBIT-MVC/docs/ORBIT-Project-Presentation.pdf?raw=true) |

## ⚡ Getting Started

**Requirements:** Windows, [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and SQL Server on `localhost` with Windows sign-in. [Ollama](https://ollama.com) is needed only for the AI features.

1. **Get the code**

   ```powershell
   git clone -b orbit-mvp-integration https://github.com/abdallahaltamimi1/Orbit.git
   cd Orbit/ORBIT-MVC
   ```

2. **Create the database**

   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = "Development"
   $env:Orbit__DevelopmentDatabase = "ORBIT_Development"
   dotnet tool restore
   dotnet ef database update --project Orbit.Web
   ```

3. **Run ORBIT**

   ```powershell
   dotnet run --project Orbit.Web --launch-profile http
   ```

4. Open the address shown in the terminal, for example <https://localhost:5153>.

---

<div align="center">

**Project Status:** 🚧 Under Development

ORBIT is an evolving project, with features and improvements being developed progressively.

</div>
