# OrbitPublicGuide

The ORBIT robot as a companion on the public pages: Home, About, Contact, Pricing, Teaching opportunities, Lessons and Laboratories.
It says hello, offers one or two useful answers, and shows a page part by part when somebody wants that. It is not a chat window:
its words stand beside its face, and the visitor's answers are buttons.

## Use it on a page

```cshtml
@await Component.InvokeAsync("OrbitPublicGuide", new { page = "Home" })
```

A new page needs one entry in `Scripts` (`ViewComponents/OrbitPublicGuideViewComponent.cs`) and its texts in
`Resources/PublicGuideResource.resx` (Arabic) and `PublicGuideResource.en.resx` (English). `Focus` is a CSS selector: the part
of the page that the light surrounds while the robot talks about it. A selector that finds nothing is ignored.

| File | What it does |
|---|---|
| `ViewComponents/OrbitPublicGuideViewComponent.cs` | Which page offers what. Draws nothing for signed-in people, because they have the ORBIT assistant |
| `Views/Shared/Components/OrbitPublicGuide/Default.cshtml` | The markup and the texts for the script |
| `orbit-public-guide.js` | When it speaks, looks, points, listens, steps aside or goes away |
| `orbit-public-guide.css` | Its place and the light. Only `.opg` rules, so no page changes |

## How it behaves

- It looks at the visitor while it speaks, and at the part of the page that it explains.
- It never covers what somebody needs. It measures what lies under it, moves to the freer side of the window, becomes small,
  and at last becomes the round face at the edge. Words that would cover a control are not shown.
- The guided tour moves a light from part to part. "That's enough", Escape or a click elsewhere ends it.
- A page is introduced once in 30 days. After that the robot waits quietly.
- Minimize is remembered. Hide keeps it away for 30 days on every page.
- It never takes the keyboard focus by itself, and every button works with the keyboard. Its sentences are read aloud by screen readers.
- In a form it listens quietly. On a phone with a form it begins as the small face, so the keyboard has room.
- On the contact page it thinks while the message is sent, and tells the real result.
- With reduced motion it is a picture, and the light does not travel.
- No AI request, no database, no cookie. `localStorage["orbit.public-guide"]` holds only its own settings.
- To see the first greeting again: `localStorage.removeItem("orbit.public-guide")` in the browser console.
