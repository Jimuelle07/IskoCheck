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
});