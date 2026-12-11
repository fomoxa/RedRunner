FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
RUN apt-get update \
    && apt-get install -y --no-install-recommends clang zlib1g-dev \
    && rm -rf /var/lib/apt/lists/*
ARG CORE=com.fomoxa.networking
ARG RAPIER=networking-rapier/com.fomoxa.networking.rapier
WORKDIR /src
COPY ${CORE}/Runtime/Core core/Runtime/Core
COPY ${CORE}/Runtime/Plugins core/Runtime/Plugins
COPY ${CORE}/Standalone~ core/Standalone~
COPY ${RAPIER}/Runtime/Rapier rapier/Runtime/Rapier
COPY ${RAPIER}/Runtime/Plugins/Linux rapier/Runtime/Plugins/Linux
COPY RedRunner/Assets/Scripts/RedRunner/Networking RedRunner/Assets/Scripts/RedRunner/Networking
COPY RedRunner/Assets/Scripts/RedRunner/Simulation RedRunner/Assets/Scripts/RedRunner/Simulation
COPY RedRunner/Server~ RedRunner/Server~
RUN dotnet publish RedRunner/Server~/RedRunner.Server.csproj -c Release -r linux-x64 -p:PublishAot=true -p:Core=/src/core -p:Rapier=/src/rapier -o /app
FROM mcr.microsoft.com/dotnet/runtime-deps:8.0
WORKDIR /app
COPY --from=build /app/RedRunner.Server /app/libfomoxa_rapier.so /app/LevelCatalogue.bytes ./
COPY --from=build /app/Scenes Scenes
EXPOSE 7777/udp
ENTRYPOINT ["./RedRunner.Server"]
