FROM ubuntu:22.04

RUN apt-get update && apt-get install -y --no-install-recommends \
    ca-certificates \
    libstdc++6 \
    libgcc-s1 \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY Builds/ServerLinux/ /app/
RUN chmod +x /app/PucaciServer.x86_64

ENV PORT=7777
EXPOSE 7777

CMD ["/app/PucaciServer.x86_64", "-batchmode", "-nographics", "-dedicated"]
