CONFIGURATION ?= Release
UNAME_S := $(shell uname -s)
UNAME_M := $(shell uname -m)
ifeq ($(UNAME_S),Linux)
	ifeq ($(UNAME_M),aarch64)
		TARGETPLATFORM ?= linux-arm64
	else ifeq ($(UNAME_M),arm64)
		TARGETPLATFORM ?= linux-arm64
	else
		TARGETPLATFORM ?= linux-x64
	endif
else ifeq ($(UNAME_S),Darwin)
	ifeq ($(UNAME_M),arm64)
		TARGETPLATFORM ?= osx-arm64
	else
		TARGETPLATFORM ?= osx-x64
	endif
else
	TARGETPLATFORM ?= win-x64
endif
DOTNET ?= dotnet
PYTHON ?= python3

.PHONY: all clean tests check test docs version

all:
	$(DOTNET) build nuRA2.slnx -c $(CONFIGURATION) --nologo -p:TargetPlatform=$(TARGETPLATFORM)

clean:
	$(DOTNET) clean nuRA2.slnx --nologo
	rm -rf bin OpenRA.*/obj

tests:
	$(DOTNET) build OpenRA.Test/OpenRA.Test.csproj -c Debug --nologo -p:TargetPlatform=$(TARGETPLATFORM)
	$(DOTNET) test bin/OpenRA.Test.dll --test-adapter-path:. --nologo

check:
	$(DOTNET) build nuRA2.slnx -c Debug -warnaserror --nologo -p:TargetPlatform=$(TARGETPLATFORM)
	ENGINE_DIR=.. $(DOTNET) bin/OpenRA.Utility.dll all --check-explicit-interfaces
	ENGINE_DIR=.. $(DOTNET) bin/OpenRA.Utility.dll all --check-conditional-trait-interface-overrides

test:
	ENGINE_DIR=.. $(DOTNET) bin/OpenRA.Utility.dll ra2-content --check-yaml
	@set -e; \
		out=$$(ENGINE_DIR=.. $(DOTNET) bin/OpenRA.Utility.dll ra2 --check-yaml 2>&1) || { printf '%s\n' "$$out"; exit 1; }; \
		errs=$$(printf '%s\n' "$$out" | grep -c '^Error:' || true); \
		warns=$$(printf '%s\n' "$$out" | grep -c '^Warning:' || true); \
		printf 'ra2 --check-yaml: %s errors, %s warnings\n' "$$errs" "$$warns"; \
		if [ "$$errs" -gt 0 ]; then printf '%s\n' "$$out" | grep '^Error:'; exit 1; fi

docs:
	$(PYTHON) tools/tests/roadmap_index_contract.py
	$(PYTHON) tools/tests/docs_link_integrity.py

version:
	@ver="$${VERSION:-}"; \
		if [ -z "$$ver" ] && command -v git >/dev/null 2>&1; then \
			ver=$$(git describe --tags --exact-match 2>/dev/null || printf 'git-%s' "$$(git rev-parse --short HEAD)"); \
		fi; \
		ver="$${ver:-0.1.0-dev}"; \
		printf '%s' "$$ver" > VERSION; \
		printf 'Version set to %s\n' "$$ver"
