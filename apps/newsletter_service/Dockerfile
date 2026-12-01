FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["shared/HappyHeadlines.Observability/HappyHeadlines.Observability.csproj", "/shared/HappyHeadlines.Observability/"]
COPY ["shared/src/Messaging/Messaging.csproj", "/shared/src/Messaging/"]
COPY ["newsletter_service/src/NewsletterService/NewsletterService.csproj", "src/NewsletterService/"]
RUN dotnet restore "src/NewsletterService/NewsletterService.csproj"

COPY ["shared/HappyHeadlines.Observability/", "/shared/HappyHeadlines.Observability/"]
COPY ["shared/src/Messaging/", "/shared/src/Messaging/"]
COPY ["newsletter_service/src/NewsletterService/", "src/NewsletterService/"]
RUN dotnet publish "src/NewsletterService/NewsletterService.csproj" -c Release -o /app

# Final stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final
WORKDIR /app
COPY --from=build /app .
# Chiseled image: no shell or curl, so the app probes itself (HealthProbe, R-02/D5).
# Exec form is required without a shell. 15 s keeps the cost of a new .NET process low.
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=3 CMD ["dotnet", "NewsletterService.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "NewsletterService.dll"]

