FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG SERVICE
WORKDIR /src
COPY . .
RUN dotnet restore src/${SERVICE}.Api/${SERVICE}.Api.csproj --locked-mode
RUN dotnet publish src/${SERVICE}.Api/${SERVICE}.Api.csproj -c Release --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG SERVICE
ENV SERVICE_NAME=${SERVICE}
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["/bin/sh", "-c", "exec dotnet ${SERVICE_NAME}.Api.dll"]
