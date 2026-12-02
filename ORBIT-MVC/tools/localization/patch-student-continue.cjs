// One-off: swaps the static continue-learning card in the student dashboard for the real-progress block.
const fs = require('fs');
const f = process.argv[2];
let s = fs.readFileSync(f, 'utf8');
const start = s.indexOf('<div class="orbit-continue-body">');
const endMarker = '</div></section><section class="student-upcoming"';
const end = s.indexOf(endMarker);
if (start < 0 || end < 0) throw new Error('markers not found');
const block = s.slice(start, end + '</div>'.length);
const play = (block.match(/<svg[^>]*>.*?<\/svg>/) || [''])[0];
const replacement = `<div class="orbit-continue-body">
                    @if (Model.Continue is { } next)
                    {
                        <a class="orbit-lesson-thumbnail" href="@next.Url"><img src="./assets/@next.Image" width="640" height="360" alt="@L[next.TitleKey]">${play}</a>
                        <div>
                            <h3>@L[next.TitleKey]</h3>
                            <p>@L[next.SubjectKey] · @L[next.LevelKey]</p>
                            @if (next.Percent > 0)
                            {
                                <p class="orbit-progress-note">@L["Student.Dashboard.ProgressPercent", next.Percent]</p>
                                <span class="orbit-progress-track" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-valuenow="@next.Percent"><span style="width:@(next.Percent)%"></span></span>
                            }
                            else
                            {
                                <p class="orbit-progress-note">@L["Student.Dashboard.NextAvailable"]</p>
                            }
                            <a class="button primary" href="@next.Url">@L[next.Percent > 0 ? "Student.Dashboard.ContinueLesson" : "Student.Dashboard.StartLesson"]${play}</a>
                        </div>
                    }
                    else
                    {
                        <div>
                            <h3>@L["Student.Dashboard.AllDoneTitle"]</h3>
                            <p>@L["Student.Dashboard.AllDoneText"]</p>
                            <a class="button primary" href="/lessons/lessons.html">@L["Student.Dashboard.TileLessons"]</a>
                        </div>
                    }
                </div>`;
s = s.slice(0, start) + replacement + s.slice(end + '</div>'.length);
fs.writeFileSync(f, s);
console.log('patched');
