# Build context: publish/mockserver (self-contained linux-x64 publish output)
FROM mcr.microsoft.com/dotnet/runtime-deps:8.0

WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    PATHBASE=/testBuilder \
    PUBLIC_BASE_URL=https://spb-hubelma-dev.office.lenta.com/testBuilder

COPY . /app/
RUN chmod +x /app/TestBuilder.MockServer

USER $APP_UID
EXPOSE 8080

ENTRYPOINT ["/app/TestBuilder.MockServer"]
