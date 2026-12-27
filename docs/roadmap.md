# Roadmap

Plan from late December 2026 to final delivery (semester 2, week 10: 22–26 March 2027, exact date to be
confirmed). Issue numbers refer to the GitHub issues.

## Progress (27 December 2026)

Weeks 1–3 (accounts) and the missed-bus reports from weeks 4–5 were finished early, in pull requests #76 to
#81. Next, from testing the reports on the live site:

1. A review note from the admin on approve or reject, shown to the contributor; the admin can set a temporary
   password, and the login page says to contact the admin if a password is forgotten.
2. A route search page, so routes can be found by the names people use (E1, F1, 39A), with reliability and
   live buses for the route (partly #13).
3. Evidence on the admin review page: the trips scheduled at the reported stop around the reported time, each
   marked cancelled, seen or never seen, so a report can be checked against the data. Needs the static
   `stop_times.txt`, `trips.txt` and calendar files loaded into a small indexed database.

Then the rest of weeks 4–5: favourite stops in the browser (#14) and the collector status page (#25).

## 1. Must do (viva minimum technical standards)

In this order, because each step depends on the one before.

| Weeks | Work | Issues |
| --- | --- | --- |
| Holidays | ~~Identity design note~~ ([identity-design.md](identity-design.md), done), design-decision log, confirm the deadline and submission contents with the college | — |
| 1–3 (done) | Login with ASP.NET Core Identity, for contributors only (the public never logs in): Admin and Contributor roles, admin page to create, edit and deactivate users, protected pages, session expiry. Brings in EF Core migrations. | #28 |
| 4–5 | ~~Missed-bus reports from contributors, with admin approval~~ (done, #81); favourite stops in the browser; admin-only collector status page | #31, #14, #25 |
| 6–7 | UI redesign and accessibility pass (labels, keyboard, contrast, semantic HTML) | — |
| 8 | Playwright end-to-end tests; classmate testing through GitHub Issues | — |
| 9 | Feature freeze: documentation, final report, demo rehearsal, make the site public | #17 |

## 2. Wanted (do during the UI work in weeks 6–7, if the must-dos are on track)

Ideas partly inspired by reviewing Púca ([github.com/bugisthegod/puca](https://github.com/bugisthegod/puca),
Apache-2.0), an Irish live tracker. Only ideas are taken, no code.

1. **Smooth live movement** (#1): snap each GPS position onto the route's line from `shapes.txt` and glide the
   marker along the road between updates, instead of jumping.
2. **Ghost bus warning**, the feature no other Irish app has:
   * live: a trip that TripUpdates says is running but that has no GPS position is labelled
     "not tracked live" instead of showing a confident arrival time;
   * history: show the route's silent share over the last 14 days (for example "13% of trips silent").
3. **Map layer switch and route filter** (#13): show only stops, only live buses, or one route.
4. **Marker clustering**: group nearby buses when zoomed out (about 1,500 markers at peak).
5. **Comparison page** (#18): the NTA comparison and international context from
   [validation.md](validation.md) as a page in the app.

## 3. Nice to have (only if there is time left)

* Stop list with scheduled and expected times, including skipped stops (#9, #10). Needs the collector to
  keep per-stop times from TripUpdates.
* Second-city collector for validation: Wellington first, then Helsinki.
* Reliability by time of day and over a chosen date range (#20, #21); CSV export (#22).
* A small Angular (TypeScript) page, as suggested by the supervisor.
* Stretch stories: rate a route, route recommendations (#29, #30).
* Compare missed-bus reports with silent trips, as a validation from real passengers.
