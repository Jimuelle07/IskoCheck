# data

Source directory data used for a one-off production import on 2026-12-11. The app does not read or seed from this file at runtime.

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

### Production mapping

The import populated **79 offices and 360 service windows**. It is not a recurring synchronization job; later edits to the JSON do not update the database.

- Each directory entry becomes an office, retaining its name, kind and sort order.
- `Building` combines the source building and wing when present; unknown locations stay null.
- Coordinates are copied as-is: 38 offices have OSM coordinates at 15 buildings; 41 remain unplaced. Building centroids are not verified office entrances.
- Each directory section becomes a service window. The 6 offices without sections receive one `Main office` window.
- Window descriptions retain directory phone lines; `RoleLabel` is `Office staff`.
- The long section name `Institute of Non-Traditional Study Program (NTSP) and Expanded Tertiary Education Equivalency and Accreditation Program (ETEEAP)` is shortened to `Institute of Non-Traditional Study Program (NTSP) and ETEEAP`; its full name is retained in the description.

Development's `DbSeeder` remains separate: 2 demo offices and 4 windows, only in Development.


Rules for edits:

- No staff names (FR-013).
- Every location needs a source; never guess a room or coordinate.
- Coordinates from OpenStreetMap are © OpenStreetMap contributors (ODbL) and need that attribution wherever they are shown.
