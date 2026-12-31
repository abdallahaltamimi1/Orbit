using Microsoft.AspNetCore.Html;

namespace Orbit.Web.Models;

// Data for the SHARED UI partial views in Views/Shared/Ui. Each partial renders the approved design of one component, so a change to
// the partial (or to the o-* CSS it uses) reaches every page that uses it. See docs/ORBIT-UI.md and the showcase at /design-system.

/// <summary>
/// Page title block: optional small eyebrow above the title, optional lead text below it and optional action buttons on the far side.
/// Class is added to o-pagehead. The default is o-canvas-text; pass "" for a header without it.
/// </summary>
public sealed record UiPageHeader(string Title, string? Lead = null, string? Eyebrow = null, IHtmlContent? Actions = null, string Class = "o-canvas-text");

/// <summary>
/// A statistics card (o-kpi): a big value with its label.
/// Tone "ai", "gold" or "neutral" only colours the icon; "brand", "info", "success", "warning" or "danger" tint the whole card.
/// With Href the card is a link (use it to filter a list) and Selected marks the link that is active (aria-current).
/// Class adds layout classes to the card itself, for example "o-c-3" inside an o-grid.
/// </summary>
public sealed record UiStat(string Label, string Value, string? Hint = null, string? Icon = null, string Tone = "", string? Href = null, bool Selected = false, string Class = "");

/// <summary>One entry of an o-facts list: a small icon, a quiet label and the value. Set Dir to "ltr" for dates and numbers inside Arabic text.</summary>
public sealed record UiFact(string Icon, string Label, string Value, string? Dir = null);

/// <summary>
/// An empty, success or error state with an icon, a title, optional text and an optional action (usually one button).
/// Class null puts the state inside its own card. Any other value renders the state alone with these extra classes:
/// "" when the page already has a card around it, "o-card" when the state should be the card itself.
/// </summary>
public sealed record UiState(string Kind, string Icon, string Title, string? Text = null, IHtmlContent? Action = null, string? Class = null);

/// <summary>
/// An attachment picker: choose or drop files, preview, remove and replace them before a form is sent.
/// MaxFileBytes, MaxFiles and Types should mirror the server's upload rules; the server still checks every file.
/// Types is a comma list of extensions (default: PDF and images). When you pass Types, pass a Hint that names them.
/// </summary>
public sealed record UiAttachmentPicker(string Prefix, int MaxFiles, int MaxFileBytes, string? Types = null, string? Hint = null);
