FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY NorthPole.Architecture.csproj ./
RUN dotnet restore NorthPole.Architecture.csproj
COPY . .
RUN dotnet publish NorthPole.Architecture.csproj -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "NorthPole.Architecture.dll"]
