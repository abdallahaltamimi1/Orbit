# ORBIT recruitment data requirements for Claude Code

Teacher recruitment is a core workflow. Keep teaching opportunities, applications, portfolios, invitations, recruitment interviews and educational meetings independently reachable. The following requests describe missing data for a future backend change. This UI pass leaves authorizations, database structures and publication rules in place.

## Vacancy listings

| Need | Current behavior | Requested server support |
| --- | --- | --- |
| Publication time | The list and detail models expose CreatedAt. Both languages label this as creation time. A draft can be published later. | Expose nullable PublishedAt on JobCard and the detail model. Validate whether a JobPublished audit event reliably identifies publication. Return only the timestamp, never audit identities, reasons or snapshots. Keep missing values unknown. |
| Grades, experience and logo | JobCard has Id, Title, School, Subject, Location, Employment, Status and CreatedAt. The UI progressively loads available facts through the existing authorized detail view for nearby public results, at most two at once. A school initial covers a missing or failed logo. | Project Grades, Experience and an optional approved logo URL in the same result query. Preserve the approved-school and published-vacancy checks. Continue serving images through the existing logo route. Retire the per-card requests when this projection is available. |
| Filter choices | Subject and location suggestions come from the page of results. Grade suggestions come from the loaded details. Free text and the existing GET parameters remain available. The grade filter currently searches a string. | Return localized options over the authorized result set before pagination, optionally with counts. Agree how structured ranges should match before changing search behavior. Preserve existing bookmarked links, manual search and the experience limit of 0 through 60. |

## Teacher portfolio

- ProfileModel supplies a name, specialization and years of experience. These drive the initials and headline. Add an optional, access-controlled photo and a teacher-authored professional headline if the product owner approves. Do not derive either from private contact or account details.
- Positions, education and certifications are text. The view preserves line order. Future structured entries should support optional dates, title, institution or employer, issuing organization, teacher-defined order and an explicit ongoing flag. Preserve historical text. A certificate needs a trusted verification source before it can be called verified.
- The profile uses up to six public channels and six public contributions returned by the existing query. Add authorized paging if a complete archive is required. Avoid exposing private channel, school or student activity, even through totals.
- Retain the owner path, authorized school context, Available and ShareWithSchools checks. CV access also requires a stored file and the existing ShareCV authorization for schools. Check file access again at download time. Omit private storage paths and permanent public CV links.

## Acceptance criteria for a later backend change

1. A delayed publication displays its actual publication date. Older records with no reliable event retain the creation label.
2. Compare Arabic and English search results across multiple pages. Drafts, closed opportunities and unapproved schools stay outside public listings and filter suggestions.
3. Verify missing and existing logos, withheld CVs, removed school membership and cross-school requests. Check that no unauthorized profile, file, audit or interview information is disclosed.
4. Preserve duplicate and stale-write protection. Verify both final decisions, automatic interview cancellations and the existing roster behavior. Accepted is an application outcome. It does not itself establish a teaching assignment.
