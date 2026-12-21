#!/usr/bin/env python3
import json
import re
import sys
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
CONTROLLERS = ROOT / "Presentation" / "Api" / "Controllers"
COLLECTION = ROOT / "docs" / "postman" / "FarmerFriendly.postman_collection.json"
CLASS_ROUTE = re.compile(r'\[Route\("([^"]*)"\)\][\s\S]*?\bclass\s+\w+Controller\b')
HTTP_ROUTE = re.compile(
    r'\[\s*Http(Get|Post|Put|Patch|Delete|Head|Options)'
    r'(?:\s*\(\s*"([^"]*)"(?:[^)]*)\))?',
    re.IGNORECASE,
)


def route_key(method: str, path: str) -> tuple[str, str]:
    path = re.sub(r"\{[^{}]+\}", "{}", path.strip("/"))
    return method.upper(), "/" + path


def controller_routes() -> set[tuple[str, str]]:
    routes = set()
    for source_path in CONTROLLERS.rglob("*.cs"):
        source = source_path.read_text(encoding="utf-8-sig")
        controller = CLASS_ROUTE.search(source)
        if not controller:
            if re.search(r"\bclass\s+\w+Controller\b", source) and not re.search(
                r"\babstract\s+class\s+\w+Controller\b", source
            ):
                raise ValueError(f"No controller route attribute found in {source_path}")
            continue
        prefix = controller.group(1).strip("/")
        for action in HTTP_ROUTE.finditer(source):
            suffix = (action.group(2) or "").strip("/")
            path = "/".join(part for part in (prefix, suffix) if part)
            routes.add(route_key(action.group(1), path))
    return routes


def collection_routes() -> set[tuple[str, str]]:
    data = json.loads(COLLECTION.read_text(encoding="utf-8"))
    routes = set()

    def visit(items: list[dict]) -> None:
        for item in items:
            request = item.get("request")
            if request:
                url = request.get("url", "")
                raw = url if isinstance(url, str) else url.get("raw", "")
                start = raw.find("/api/v1")
                if start >= 0:
                    path = raw[start:].split("?", 1)[0].split("#", 1)[0]
                    path = re.sub(r"\{\{[^{}]+\}\}", "{}", path)
                    routes.add(route_key(request.get("method", "GET"), path))
            visit(item.get("item", []))

    visit(data.get("item", []))
    return routes


def covers(expected: tuple[str, str], actual: tuple[str, str]) -> bool:
    if expected[0] != actual[0]:
        return False
    expected_parts = expected[1].strip("/").split("/")
    actual_parts = actual[1].strip("/").split("/")
    return len(expected_parts) == len(actual_parts) and all(
        expected_part == "{}" or expected_part == actual_part
        for expected_part, actual_part in zip(expected_parts, actual_parts)
    )


def main() -> int:
    expected = controller_routes()
    actual = collection_routes()
    missing = sorted(route for route in expected if not any(covers(route, item) for item in actual))
    if missing:
        print(f"Missing {len(missing)} controller route(s):")
        for method, path in missing:
            print(f"  {method} {path}")
        return 1

    print(f"Covered all {len(expected)} controller routes; none are missing.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
