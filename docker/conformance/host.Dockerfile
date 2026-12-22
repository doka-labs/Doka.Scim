# Builds the reference host and its database from the checked-out sources. The build stage restores the locked
# dependency graph, publishes the host, checks the EF Core migrations against the model and writes the schema
# script; the database stage starts MariaDB with that script, the host stage runs the published host.

FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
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

# WHY: The same image reference as the mariadb123 service of docker/compose.yml; the conformance workflow
# compares both lines.
FROM mariadb:12.3.4@sha256:7a6c5d2070f93bb2b233ca818e46dc5ae2f25dd655f794e5216e36dba2d114a3 AS database
COPY --from=build /out/sql/00-schema.sql /docker-entrypoint-initdb.d/

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4 AS host
COPY --from=build /out/app /app
# WHY: The host keeps its data protection key ring here when security events are on; a volume mounted at this path
# takes over the owner, so the playground's keys outlive a restart.
RUN install -d -o app -g app /home/app/keys
# WHY: The host reads appsettings.json from its content root, the working directory, where the run mounts the
# settings, the certificate and the CA of the run.
WORKDIR /config
USER app
ENTRYPOINT ["dotnet", "/app/Doka.Scim.ReferenceHost.dll"]
