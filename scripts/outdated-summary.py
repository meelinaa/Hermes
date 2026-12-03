"""Turns the output of `dotnet list package --outdated --format json` into a Markdown table, one line per package.
Usage: python3 scripts/outdated-summary.py outdated.json"""
import json
import pathlib
import sys

with open(sys.argv[1], encoding="utf-8") as file:
    report = json.load(file)

# Central package management: the same package appears in several projects, but has one version.
packages = {}
for project in report.get("projects", []):
    project_name = pathlib.PurePath(project["path"].replace("\\", "/")).stem
    for framework in project.get("frameworks", []):
        for package in framework.get("topLevelPackages", []):
            entry = packages.setdefault(
                package["id"],
                {"current": package["resolvedVersion"], "latest": package["latestVersion"], "projects": set()})
            entry["projects"].add(project_name)

print("## Newer NuGet packages")
print()
if not packages:
    print("All packages are up to date.")
else:
    print("Update them in `Directory.Packages.props`, then run all tests. A new major version can need a newer .NET or other changes.")
    print()
    print("| Package | Current | Latest | Update | Projects |")
    print("|---|---|---|---|---|")
    for name in sorted(packages, key=str.lower):
        entry = packages[name]
        kind = "major" if entry["current"].split(".")[0] != entry["latest"].split(".")[0] else "minor or patch"
        print(f"| {name} | {entry['current']} | {entry['latest']} | {kind} | {', '.join(sorted(entry['projects']))} |")
