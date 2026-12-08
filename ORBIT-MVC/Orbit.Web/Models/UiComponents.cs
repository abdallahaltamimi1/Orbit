using Microsoft.AspNetCore.Html;

namespace Orbit.Web.Models;

// Data for the SHARED UI partial views in Views/Shared/Ui. Each partial renders the approved design of one component, so a change to
// the partial (or to the o-* CSS it uses) reaches every page that uses it. See docs/ORBIT-UI.md and the showcase at /design-system.

/// <summary>Page title block: optional small eyebrow above the title, optional lead text below it and optional action buttons on the far side.</summary>
public sealed record UiPageHeader(string Title, string? Lead = null, string? Eyebrow = null, IHtmlContent? Actions = null);

/// <summary>
/// A statistics card (o-kpi): a big value with its label.
/// Tone "ai", "gold" or "neutral" only colours the icon; "brand", "info", "success", "warning" or "danger" tint the whole card.
/// With Href the card is a link (use it to filter a list) and Selected marks the link that is active (aria-current).
/// </summary>
public sealed record UiStat(string Label, string Value, string? Hint = null, string? Icon = null, string Tone = "", string? Href = null, bool Selected = false);

/// <summary>One entry of an o-facts list: a small icon, a quiet label and the value. Set Dir to "ltr" for dates and numbers inside Arabic text.</summary>
public sealed record UiFact(string Icon, string Label, string Value, string? Dir = null);

/// <summary>An empty, success or error state with an icon, a title, optional text and an optional action (usually one button).</summary>
public sealed record UiState(string Kind, string Icon, string Title, string? Text = null, IHtmlContent? Action = null);

/// <summary>An attachment picker: choose, list and remove files before a form is sent. MaxFileBytes and MaxFiles should mirror the server's upload limits.</summary>
public sealed record UiAttachmentPicker(string Prefix, int MaxFiles, int MaxFileBytes);
