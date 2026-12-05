# data

Reference data that is not loaded by the app yet.

## pup-main-offices.json

Every office in PUP's official contact directory for the A. Mabini (Main) Campus, Sta. Mesa, retrieved 2026-12-05 from <https://www.pup.edu.ph/about/contactinformation>. Branch and satellite campuses are excluded.

| Field | Meaning |
|---|---|
| `id`, `name`, `sortOrder` | Stable slug, the directory name, directory order |
| `kind` | IskoCheck `OfficeKind`: `Registrar`, `Cashier` (Fund Management Office, whose Cash Receipt Section takes payments) or `Other` |
| `category` | `executive`, `office`, `academic-unit` or `other` |
| `reportsTo` | The vice president's office the directory lists it under |
| `building`, `wing`, `floor`, `room` | Only what `locationSource` states; `null` when no source was found |
| `locationConfidence` | `official` (pup.edu.ph page), `unofficial` (older student-made PUP Citizen's Charter site, verify on site) or `osm` (an OpenStreetMap building named after the office) |
| `latitude`, `longitude`, `coordinateSource` | Centroid of the building, or of the Main Building wing, from OpenStreetMap. Not door-level; refine with the admin pin tool (FR-019) |
| `directLines`, `localNumbers`, `sections` | Phone lines and sub-units as listed in the directory |

Rules for edits:

- No staff names (FR-013).
- Every location needs a source; never guess a room or coordinate.
- Coordinates from OpenStreetMap are © OpenStreetMap contributors (ODbL) and need that attribution wherever they are shown.
