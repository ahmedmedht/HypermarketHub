#!/bin/sh
set -eu
dotnet /tools/database/Database.dll apply /src --sample
dotnet /tools/identity/Identity.Api.dll --bootstrap-owner --if-missing
