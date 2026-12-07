// Admin office pin: keep the draggable Leaflet marker and coordinate inputs in sync.

document.addEventListener("DOMContentLoaded", () => {
    const mapContainer = document.getElementById("admin-pin-map");
    if (!mapContainer) {
        return;
    }

    const latitude = document.getElementById("Latitude");
    const longitude = document.getElementById("Longitude");
    const position = [Number(mapContainer.dataset.lat), Number(mapContainer.dataset.lng)];
    const map = L.map(mapContainer).setView(position, 17);

    L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
        attribution: "© OpenStreetMap contributors",
        maxZoom: 19
    }).addTo(map);

    const marker = L.marker(position, { draggable: true }).addTo(map);
    marker.on("dragend", () => {
        const point = marker.getLatLng();
        latitude.value = point.lat.toFixed(6);
        longitude.value = point.lng.toFixed(6);
        latitude.dispatchEvent(new Event("change", { bubbles: true }));
        longitude.dispatchEvent(new Event("change", { bubbles: true }));
    });

    const moveMarker = () => {
        const lat = latitude.valueAsNumber;
        const lng = longitude.valueAsNumber;
        if (!Number.isFinite(lat) || lat < -90 || lat > 90
            || !Number.isFinite(lng) || lng < -180 || lng > 180) {
            return;
        }

        marker.setLatLng([lat, lng]);
        map.panTo([lat, lng]);
    };

    latitude.addEventListener("change", moveMarker);
    longitude.addEventListener("change", moveMarker);
});
