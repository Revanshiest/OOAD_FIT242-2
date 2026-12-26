FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src
COPY Common/ Common/
COPY Game/Game.csproj Game/
COPY Game.Web/Game.Web.csproj Game.Web/
RUN dotnet restore Game.Web/Game.Web.csproj

COPY Game/ Game/
COPY Game.Web/ Game.Web/
RUN dotnet publish Game.Web/Game.Web.csproj -c Release --no-restore -o /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0.16
WORKDIR /app
COPY --from=build /out/ ./
RUN mkdir -p /app/data && chown app:app /app/data
USER app
EXPOSE 8080
STOPSIGNAL SIGINT
HEALTHCHECK --interval=10s --timeout=3s --start-period=5s --retries=3 \
    CMD ["bash", "-ec", "exec 3<>/dev/tcp/127.0.0.1/8080; printf 'GET / HTTP/1.1\\r\\nHost: localhost:8080\\r\\nConnection: close\\r\\n\\r\\n' >&3; grep -q '^HTTP/1[.][01] 200 ' <&3"]
ENTRYPOINT ["dotnet", "Game.Web.dll"]
CMD ["--lan", "0.0.0.0"]
