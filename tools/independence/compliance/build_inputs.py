"""Narrow static inventory of explicit Docker build requests. No shell execution or resolution."""
from __future__ import annotations

import re


GO = re.compile(r"go\s+(get|install|mod download|mod edit)\s+(.+)")
PIN = re.compile(r"([A-Za-z0-9_.-]+\.[A-Za-z]+/[\w./-]+)@(v[0-9][\w.+-]*|[a-f0-9]{40})")
REMOTE = re.compile(r"git remote add origin https://(github\.com/[\w.-]+/[\w.-]+)\.git")
FETCH = re.compile(r"git fetch --depth=1 origin ([a-f0-9]{40})")


def runs(text):
    """Collect literal RUN lines and their backslash continuations, retaining the starting line."""
    command, start = "", 0
    for no, line in enumerate(text.splitlines(), 1):
        line = line.strip()
        if not line or line.startswith("#"):
            continue
        if not command:
            if not line.upper().startswith("RUN "):
                continue
            start = no
            line = line[4:]
        if line.endswith("\\"):
            command += line[:-1] + " "
        else:
            yield start, command + line
            command = ""


def build_inputs(report):
    for path in report.t.files:
        if not path.lower().endswith("dockerfile"):
            continue
        for no, line in runs(report.t.text(path)):
            location = path + "#" + str(no)
            remote = None
            position = 0
            for command in re.split(r"\s*(?:&&|\|\||;)\s*", line):
                match = REMOTE.fullmatch(command)
                if match:
                    remote = match[1]
                    continue
                fetch = FETCH.fullmatch(command)
                if fetch and remote:
                    position += 1
                    request(report, path, location, position, "git", remote, fetch[1], "docker-git-fetch")
                go = GO.fullmatch(command)
                if not go:
                    continue
                for token in go[2].split():
                    if go[1] == "mod edit" and not token.startswith("-require="):
                        continue
                    pin = PIN.fullmatch(token.removeprefix("-require="))
                    if not pin:
                        report.gap("unparsed-go-request", location)
                        continue
                    position += 1
                    operation = "docker-go-" + go[1].replace(" ", "-")
                    request(report, path, location, position, "go", pin[1], pin[2], operation)


def request(report, path, location, position, kind, name, version, operation):
    report.add("declarations", location, operation, name, version)
    ref = report.node(kind, name, version, path, f"{location}.{position}", "requested", operation)
    report.edge(path, report.root, ref, operation, name, version)
    report.counts["dockerBuildRequests"] += 1
