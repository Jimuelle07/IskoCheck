// Campus map: Leaflet setup. Built in M6-02.

document.addEventListener("DOMContentLoaded", () => {
    const mapContainer = document.getElementById("campus-map");
    if (!mapContainer) {
        return;
    }

    const map = L.map(mapContainer);

    // Centre is provisional until M6-05 confirms it.
    map.setView([14.5979, 121.0108], 17);

    L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
        attribution: "© OpenStreetMap contributors",
        maxZoom: 19
    }).addTo(map);

    const pinsUrl = mapContainer.dataset.pinsUrl;
    if (!pinsUrl) {
        console.error("Missing data-pins-url on #campus-map.");
        return;
    }

    fetch(pinsUrl)
        .then((response) => {
            if (!response.ok) {
                console.error("Failed to fetch pins:", response.status, response.statusText);
                return null;
            }
            return response.json();
        })
        .then((pins) => {
            if (!pins) {
                return;
            }
            console.log("Pins data:", pins);
            // F3 marker creation goes here next
            const pinClassByState = {
                Open: "map-pin--open",
                Limited: "map-pin--limited",
                Closed: "map-pin--closed",
                Unconfirmed: "map-pin--unconfirmed",
                Suspended: "map-pin--suspended"
            };

            pins.forEach((pin) => {
                if (typeof pin.lat !== "number" || typeof pin.lng !== "number") {
                    return;
                }

                const stateClass = pinClassByState[pin.worstState] ?? "map-pin--unconfirmed";

                const icon = L.divIcon({
                    className: `map-pin ${stateClass}`,
                    iconSize: [26, 26]
                });

                const popupLabel = document.createElement("span");
                popupLabel.textContent = pin.name ?? "";

                L.marker([pin.lat, pin.lng], {
                    icon,
                    title: pin.name ?? ""
                })
                    .addTo(map)
                    .bindPopup(popupLabel);
            });
        })
        .catch((err) => {
            console.error("Network error while fetching pins:", err);
        });
});