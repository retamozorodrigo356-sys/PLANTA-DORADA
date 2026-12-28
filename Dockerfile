FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ["src/InventarioMinero.Models/InventarioMinero.Models.csproj", "src/InventarioMinero.Models/"]
COPY ["src/InventarioMinero.DAL/InventarioMinero.DAL.csproj", "src/InventarioMinero.DAL/"]
COPY ["src/InventarioMinero.BLL/InventarioMinero.BLL.csproj", "src/InventarioMinero.BLL/"]
COPY ["src/InventarioMinero.Web/InventarioMinero.Web.csproj", "src/InventarioMinero.Web/"]

RUN dotnet restore "src/InventarioMinero.Web/InventarioMinero.Web.csproj"

COPY ["src/InventarioMinero.Models/", "src/InventarioMinero.Models/"]
COPY ["src/InventarioMinero.DAL/", "src/InventarioMinero.DAL/"]
COPY ["src/InventarioMinero.BLL/", "src/InventarioMinero.BLL/"]
COPY ["src/InventarioMinero.Web/", "src/InventarioMinero.Web/"]

RUN dotnet publish "src/InventarioMinero.Web/InventarioMinero.Web.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
ENV TZ=America/Lima
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "InventarioMinero.Web.dll"]
