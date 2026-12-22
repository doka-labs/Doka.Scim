# Builds the reference host and its database from the checked-out sources. The build stage restores the locked
# dependency graph, publishes the host, checks the EF Core migrations against the model and writes the schema
# script; the schema stage hands that script to the database, the host stage runs the published host.

FROM mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src
COPY . .
RUN dotnet tool install dotnet-ef --version 10.0.16 --tool-path /tools
RUN dotnet restore samples/Doka.Scim.ReferenceHost --locked-mode
RUN dotnet publish samples/Doka.Scim.ReferenceHost --no-restore --configuration Release -p:UseAppHost=false \
    --output /out/app
RUN /tools/dotnet-ef migrations has-pending-model-changes --no-build --configuration Release \
        --project samples/Doka.Scim.ReferenceHost --context ReferenceContext \
    && /tools/dotnet-ef migrations script --no-build --configuration Release \
        --project samples/Doka.Scim.ReferenceHost --context ReferenceContext --output /out/sql/00-schema.sql

# WHY: The database runs the mariadb123 image of docker/compose.yml, the only pin of that image, and starts with
# the script this stage copies into its init volume.
FROM build AS schema
ENTRYPOINT ["cp", "/out/sql/00-schema.sql", "/schema/"]

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9 AS host
COPY --from=build /out/app /app
# WHY: The host keeps its data protection key ring here when security events are on; a volume mounted at this path
# takes over the owner, so the playground's keys outlive a restart.
RUN install -d -o app -g app /home/app/keys
# WHY: The host reads appsettings.json from its content root, the working directory, where the run mounts the
# settings, the certificate and the CA of the run.
WORKDIR /config
USER app
ENTRYPOINT ["dotnet", "/app/Doka.Scim.ReferenceHost.dll"]
