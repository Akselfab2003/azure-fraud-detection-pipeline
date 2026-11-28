# One image definition for all services; azure.yaml picks the project with PROJECT.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG PROJECT
WORKDIR /repo
COPY Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet publish "src/$PROJECT/$PROJECT.csproj" -c Release -o /app -p:UseAppHost=false

# The ASP.NET runtime is needed by the workers too (ServiceDefaults references it).
FROM mcr.microsoft.com/dotnet/aspnet:11.0
ARG PROJECT
ENV APP_DLL=$PROJECT.dll
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\""]
