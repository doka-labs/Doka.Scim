# Builds the reference host and its database from the checked-out sources. The build stage restores the locked
# dependency graph, publishes the host, checks the EF Core migrations against the model and writes the schema
# script; the schema stage hands that script to the database, the host stage runs the published host.

FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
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

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS host
COPY --from=build /out/app /app
# WHY: The host keeps its data protection key ring here when security events are on; a volume mounted at this path
# takes over the owner, so the playground's keys outlive a restart.
RUN install -d -o app -g app /home/app/keys
# WHY: The host reads appsettings.json from its content root, the working directory, where the run mounts the
# settings, the certificate and the CA of the run.
WORKDIR /config
USER app
ENTRYPOINT ["dotnet", "/app/Doka.Scim.ReferenceHost.dll"]
