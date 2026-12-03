import urllib.request
import os

files = {
    "three.min.js": "https://cdnjs.cloudflare.com/ajax/libs/three.js/r128/three.min.js",
    "chart.umd.min.js": "https://cdn.jsdelivr.net/npm/chart.js@4.4.0/dist/chart.umd.min.js",
    "signalr.min.js": "https://cdn.jsdelivr.net/npm/@microsoft/signalr@8.0.0/dist/browser/signalr.min.js",
    "GLTFLoader.js": "https://cdn.jsdelivr.net/npm/three@0.128.0/examples/js/loaders/GLTFLoader.js",
}

base_dir = r"f:\上位机软件\turso\turso\DigitalTwin.Api"

targets = [
    os.path.join(base_dir, "wwwroot", "js"),
    os.path.join(base_dir, "publish", "wwwroot", "js"),
]

for name, url in files.items():
    print(f"Downloading {name} from {url}...")
    data = urllib.request.urlopen(url).read()
    for target_dir in targets:
        os.makedirs(target_dir, exist_ok=True)
        filepath = os.path.join(target_dir, name)
        with open(filepath, "wb") as f:
            f.write(data)
        print(f"  Saved to {filepath}")

print("All files downloaded successfully!")