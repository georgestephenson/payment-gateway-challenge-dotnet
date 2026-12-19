FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /source

# Restore first, so a code change doesn't download the packages again.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig .globalconfig ./
COPY src/PaymentGateway.Api/PaymentGateway.Api.csproj src/PaymentGateway.Api/packages.lock.json src/PaymentGateway.Api/
RUN dotnet restore src/PaymentGateway.Api --locked-mode

COPY src/ src/
RUN dotnet publish src/PaymentGateway.Api --no-restore --output /app

# Chiseled images have no shell or package manager, and run as a non-root user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb
WORKDIR /app
COPY --from=build /app .
# APP_UID is a number set by the base image, which hadolint can't see.
# hadolint ignore=DL3066
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "PaymentGateway.Api.dll"]
