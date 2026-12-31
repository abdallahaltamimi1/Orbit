// Fictional school applications for the browser and HTTP tests. Every call gives a different school, so runs never collide.
const { randomInt } = require('node:crypto');
const pdf = name => ({ name, mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj 2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj 3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF') });
const digits = length => Array.from({ length }, () => randomInt(1, 10)).join('');

/** Multipart fields of a complete private-school application (without account fields). */
const application = (extra = {}) => ({ SchoolType: 'Private', Governorate: 'Amman', EducationDirectorate: 'Test directorate', Address: 'Test street 1',
  Phone: '+962 6 500 0000', ApplicantName: 'Test Applicant', ApplicantJobTitle: 'Principal', LicenseNumber: 'T-' + digits(9),
  NationalNumber: digits(12), Evidence: pdf('license.pdf'), ...extra });

/** The three checks as the review page posts them. `page` is the HTML of the review page. */
const checks = page => ({ legitimacy: 'true', information: 'true', authorization: 'true', note: 'Confirmed by phone',
  version: page.match(/name="version" value="([0-9A-F]{16})"/)?.[1] ?? '' });
const page = async (ctx, path) => (await ctx.get(path)).text();
const token = html => html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1] ?? '';

/** Registers a school with a complete application, using a Playwright request context. */
const registerSchool = async (ctx, name, email, password) => { const path = '/school-registration/school-registration.html';
  return ctx.post(path, { maxRedirects: 0, multipart: { ...application({ Name: name }), email, password, confirmPassword: password,
    __RequestVerificationToken: token(await page(ctx, path)) } }); };

/** Records the three checks on a pending application, as the platform admin does before approving. */
const verifySchool = async (admin, reviewId) => { const path = '/admin/school-reviews/' + reviewId, html = await page(admin, path);
  return admin.post(path + '/verify', { maxRedirects: 0, form: { ...checks(html), __RequestVerificationToken: token(html) } }); };
module.exports = { application, checks, digits, pdf, registerSchool, verifySchool };
