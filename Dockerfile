# RentCare all-in-one image (used by Render): API + manager dashboard (/) + tenant and worker app (/mobile/)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY Directory.Build.props Directory.Packages.props ./
COPY database/ database/
COPY src/ src/
COPY docker/appsettings.web.json src/RentCare.Web/wwwroot/appsettings.json
COPY docker/appsettings.web.json src/RentCare.Mobile.Preview/wwwroot/appsettings.json
RUN sed -i 's|<base href="/" />|<base href="/mobile/" />|' src/RentCare.Mobile.Preview/wwwroot/index.html
# One at a time: parallel WebAssembly builds need more memory than small build machines have
# ReadyToRun compiles the API ahead of time, so a sleeping free instance starts faster
RUN dotnet publish src/RentCare.Api/RentCare.Api.csproj -c Release -r linux-x64 --self-contained false -p:PublishReadyToRun=true -o /out/api \
 && dotnet publish src/RentCare.Web/RentCare.Web.csproj -c Release -o /out/web \
 && dotnet publish src/RentCare.Mobile.Preview/RentCare.Mobile.Preview.csproj -c Release -o /out/mobile

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out/api ./
COPY --from=build /out/web/wwwroot ./wwwroot
COPY --from=build /out/mobile/wwwroot ./wwwroot/mobile
ENV ASPNETCORE_ENVIRONMENT=Production DOTNET_gcServer=0
USER $APP_UID
EXPOSE 10000
# Render provides PORT
CMD ["sh", "-c", "ASPNETCORE_HTTP_PORTS=${PORT:-10000} exec dotnet RentCare.Api.dll"]
