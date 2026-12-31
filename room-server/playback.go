package main

import "time"

func (s *RoomStore) advanceOverdueTracks(now time.Time) {
	s.mu.RLock()
	rooms := make([]*Room, 0, len(s.rooms))
	for _, room := range s.rooms {
		rooms = append(rooms, room)
	}
	s.mu.RUnlock()
	for _, room := range rooms {
		if err := room.finishTrack("", "", now); err != nil {
			s.logf("track_advance_failed room_id=%q error=%q", room.config.ID, err)
		}
	}
}

// An empty queue ID is reserved for the server timer. Check and advance under
// the same lock so a concurrent skip or administrator report cannot skip twice.
func (r *Room) finishTrack(queueID, memberID string, now time.Time) error {
	r.mu.Lock()
	message, err := r.finishTrackLocked(queueID, memberID, now)
	r.mu.Unlock()
	if message != nil {
		broadcastRoomSnapshot(r)
		broadcastRoomEvent(r, Event{Type: "chat", Data: *message})
	}
	return err
}

func (r *Room) finishTrackLocked(queueID, memberID string, now time.Time) (*ChatMessage, error) {
	state := &r.state
	item := state.Current
	if item == nil || !state.Playback.Playing {
		return nil, nil
	}
	if queueID == "" {
		length := item.Music.Length
		if item.Music.Type == "migu" && length > 0 && length < 1000 {
			length *= 1000
		}
		if len(r.connections) == 0 || length <= 0 || state.Playback.UpdatedAt.IsZero() ||
			currentPosition(state.Playback, now)-10000 < length {
			return nil, nil
		}
	} else if item.ID != queueID {
		return nil, nil
	}
	// Work on a copy until the updated queue has been persisted.
	before := *state
	state.Queue = append([]QueueItem(nil), state.Queue...)
	state.Current = advanceQueueItem(state, state.QueueLoop)
	state.Playback = PlaybackState{Playing: state.Current != nil, UpdatedAt: now}
	operation := "播放结束，点歌列表已播放完"
	if state.Current != nil {
		if state.Current.ID == item.ID {
			// Single-track repeat needs a new identity for late ended events.
			state.Current.ID = randomID(12)
		}
		operation = "播放结束，自动切歌：《" + sanitizeName(state.Current.Music.Name, 120) + "》"
	}
	state.Version++
	if err := r.saveStateLocked(); err != nil {
		*state = before
		return nil, err
	}
	nickname := r.config.Members[memberID].Nickname
	message := operationChatMessage(memberID, nickname, operation, now, false)
	return &message, nil
}
