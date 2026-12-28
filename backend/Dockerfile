FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/WorkforceIQ.Api/WorkforceIQ.Api.csproj WorkforceIQ.Api/
RUN dotnet restore WorkforceIQ.Api/WorkforceIQ.Api.csproj
COPY src/WorkforceIQ.Api WorkforceIQ.Api
RUN dotnet publish WorkforceIQ.Api/WorkforceIQ.Api.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "WorkforceIQ.Api.dll"]
