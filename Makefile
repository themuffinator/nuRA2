CONFIGURATION ?= Release
TARGETPLATFORM ?= $(shell uname -s | sed -e 's/Linux/linux-x64/' -e 's/Darwin/osx-arm64/')
DOTNET ?= dotnet
PYTHON ?= python3

.PHONY: all clean tests check test docs

all:
	$(DOTNET) build nuRA2.slnx -c $(CONFIGURATION) --nologo -p:TargetPlatform=$(TARGETPLATFORM)

clean:
	$(DOTNET) clean nuRA2.slnx --nologo
	rm -rf bin OpenRA.*/obj

tests:
	$(DOTNET) build OpenRA.Test/OpenRA.Test.csproj -c Debug --nologo -p:TargetPlatform=$(TARGETPLATFORM)
	$(DOTNET) test bin/OpenRA.Test.dll --test-adapter-path:. --nologo

check:
	$(DOTNET) build nuRA2.slnx -c Debug --nologo -p:TargetPlatform=$(TARGETPLATFORM)
	ENGINE_DIR=.. $(DOTNET) bin/OpenRA.Utility.dll all --check-explicit-interfaces
	ENGINE_DIR=.. $(DOTNET) bin/OpenRA.Utility.dll all --check-conditional-trait-interface-overrides

test:
	ENGINE_DIR=.. $(DOTNET) bin/OpenRA.Utility.dll ra2-content --check-yaml
	ENGINE_DIR=.. $(DOTNET) bin/OpenRA.Utility.dll ra2 --check-yaml | tee /tmp/ra2-yaml.log && ! grep -q '^Error:' /tmp/ra2-yaml.log

docs:
	$(PYTHON) tools/tests/roadmap_index_contract.py
	$(PYTHON) tools/tests/docs_link_integrity.py
