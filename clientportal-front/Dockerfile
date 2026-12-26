# Needs the client-shell repo as a named build context, so file:../../client-shell/packages resolves as it does locally:
#   docker build --build-context client-shell=../../client-shell -t client-portal .
FROM node:24-alpine AS build
WORKDIR /work/client-portal/clientportal-front
RUN corepack enable
COPY --from=client-shell packages/client-core /work/client-shell/packages/client-core
COPY --from=client-shell packages/client-ui /work/client-shell/packages/client-ui
COPY package.json pnpm-lock.yaml pnpm-workspace.yaml ./
RUN pnpm install --frozen-lockfile
COPY . .
# The live hub's browser-facing address is baked into the Content-Security-Policy by next.config.ts at build time.
ARG PORTAL_HUB_URL=""
ENV PORTAL_HUB_URL=$PORTAL_HUB_URL
RUN pnpm build

FROM node:24-alpine AS runtime
WORKDIR /app
ENV NODE_ENV=production PORT=3300 HOSTNAME=0.0.0.0
# Next's standalone output is a small self-contained server.
COPY --from=build /work/client-portal/clientportal-front/.next/standalone ./
COPY --from=build /work/client-portal/clientportal-front/.next/static ./.next/static
USER node
EXPOSE 3300
CMD ["node", "server.js"]
