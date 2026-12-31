# Homepage commercial (approved concept A4)

`export-web.cjs` renders the approved prototype into `Orbit.Web/wwwroot/public-site/film`: for Arabic and English a 1080p film
for large screens and a smaller one for phones, both without burned-in captions (the page writes them), and a poster for the start and the end of each.

The prototype (source footage, ORBIT screen captures, script) stays outside the repository in `C:\Projects\ORBIT-Hero-Concepts`;
a copy of the approved state is in `C:\Projects\ORBIT-backups\approved-2026-12-28\hero-a4`.

1. In the prototype folder: `node serve.js`
2. Here: `HERO_NODE_MODULES=<folder with playwright> node export-web.cjs` (needs ffmpeg and Microsoft Edge). HERO_ONLY=en-small renders a single film.

Build the web project only after the script has finished: the build fails while a film file is being written.

After rendering again, raise the `?v=` number in `_HeroFilm.cshtml` and `film.js`.

The export also removes the blends between screen captures and between scenes, which looked like doubled laptops.
