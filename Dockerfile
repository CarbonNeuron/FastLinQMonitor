FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ src/
# The SDK selects the Blazor framework assets at restore time using the Razor files.
RUN dotnet publish src/FastLinQMonitor.Web -c Release --no-self-contained -o /app \
    && find /app/wwwroot/_framework -type f -name 'blazor.web*.js' | grep -q .

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FastLinQMonitor.Web.dll"]
